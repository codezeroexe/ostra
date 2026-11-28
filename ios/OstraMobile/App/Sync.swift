import CryptoKit
import Foundation
import Network
import Security

/// The QR code shown by the computer (docs/SPEC.md §4).
struct PairingCode: Codable {
    var v: Int
    var server_id, name: String
    var hosts: [String]
    var port: Int
    var cert_sha256, pair_code: String

    init?(_ text: String) {
        guard let code = try? JSONDecoder().decode(PairingCode.self, from: Data(text.utf8)), code.v == 1 else { return nil }
        self = code
    }
}

/// What is kept after pairing, in the Keychain.
struct Pairing: Codable {
    var serverId: String
    var hosts: [String]
    var port: Int
    var certSHA256, token: String

    private static var query: [String: Any] {
        [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: "app.ostra.mobile.pairing"]
    }

    static func load() -> Pairing? {
        var result: AnyObject?
        let status = SecItemCopyMatching(query.merging([kSecReturnData as String: true]) { $1 } as CFDictionary, &result)
        guard status == errSecSuccess, let data = result as? Data else { return nil }
        return try? JSONDecoder().decode(Pairing.self, from: data)
    }

    func save() throws {
        SecItemDelete(Self.query as CFDictionary)
        let item = Self.query.merging([
            kSecValueData as String: try JSONEncoder().encode(self),
            kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly,
        ]) { $1 }
        guard SecItemAdd(item as CFDictionary, nil) == errSecSuccess else { throw SyncError.failed("Could not store the pairing.") }
    }
}

enum SyncError: Error {
    case unpaired, notFound, failed(String)

    var message: String {
        switch self {
        case .unpaired: "Pair the phone again."
        case .notFound: "Could not reach the computer. Is Ostra open, and are both on the same Wi-Fi?"
        case .failed(let text): text
        }
    }
}

/// HTTPS to the computer, trusting only the certificate from the QR code.
struct SyncClient {
    let base: URL
    let token: String?
    let session: URLSession

    static func pair(_ code: PairingCode, password: String, deviceId: String, deviceName: String) async throws {
        let body = try JSONSerialization.data(withJSONObject: [
            "pair_code": code.pair_code, "password": password, "device_id": deviceId, "device_name": deviceName,
        ])
        let session = pinned(code.cert_sha256)
        defer { session.finishTasksAndInvalidate() }
        for host in await candidates(serverId: code.server_id, hosts: code.hosts, port: code.port) {
            let client = SyncClient(base: host, token: nil, session: session)
            guard let (data, status) = try? await client.call("v1/pair", body: body) else { continue }
            switch status {
            case 200:
                guard let token = (try JSONSerialization.jsonObject(with: data) as? [String: Any])?["token"] as? String
                else { throw SyncError.failed("The computer sent an unexpected answer.") }
                try Pairing(serverId: code.server_id, hosts: code.hosts, port: code.port,
                            certSHA256: code.cert_sha256, token: token).save()
                return
            case 403: throw SyncError.failed("Wrong password.")
            case 410: throw SyncError.failed("That code was used or has expired. Show a new one on the computer.")
            default: throw SyncError.failed("The computer answered \(status).")
            }
        }
        throw SyncError.notFound
    }

    /// The first address that answers at all. Any answer over the pinned connection counts, so a fault
    /// in the snapshot never stops entries from being sent.
    /// The probe is a snapshot fetch, so its body is handed back and need not be asked for twice.
    static func connect(_ pairing: Pairing) async throws -> (SyncClient, snapshot: Data?) {
        let session = pinned(pairing.certSHA256)
        for base in await candidates(serverId: pairing.serverId, hosts: pairing.hosts, port: pairing.port) {
            let client = SyncClient(base: base, token: pairing.token, session: session)
            guard let (data, status) = try? await client.call("v1/snapshot", body: nil) else { continue }
            if status == 401 { session.finishTasksAndInvalidate(); throw SyncError.unpaired }
            return (client, status == 200 ? data : nil)
        }
        session.finishTasksAndInvalidate()
        throw SyncError.notFound
    }

    /// A session keeps its delegate until it is invalidated.
    func close() { session.finishTasksAndInvalidate() }

    /// Returns why the computer rejected the entry, or nil when it has it.
    func send(_ entry: Data) async throws -> String? {
        let (data, status) = try await call("v1/entries", body: entry)
        switch status {
        case 200:
            // Sent means the computer said so, not merely that something answered 200.
            let answer = (try? JSONSerialization.jsonObject(with: data) as? [String: Any])?["status"] as? String
            guard answer == "received" || answer == "duplicate" else {
                throw SyncError.failed("The computer sent an unexpected answer.")
            }
            return nil
        case 422:
            let reason = (try? JSONSerialization.jsonObject(with: data) as? [String: Any])?["reason"] as? String
            return reason ?? "no reason given"
        case 401: throw SyncError.unpaired
        default: throw SyncError.failed("The computer answered \(status).")
        }
    }

    func snapshot() async throws -> Data {
        let (data, status) = try await call("v1/snapshot", body: nil)
        if status == 401 { throw SyncError.unpaired }
        guard status == 200 else { throw SyncError.failed("The computer answered \(status).") }
        return data
    }

    private func call(_ path: String, body: Data?) async throws -> (Data, Int) {
        var request = URLRequest(url: base.appending(path: path), timeoutInterval: 8)
        if let body {
            request.httpMethod = "POST"
            request.httpBody = body
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        if let token { request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization") }
        let (data, response) = try await session.data(for: request)
        return (data, (response as? HTTPURLResponse)?.statusCode ?? 0)
    }

    private static func pinned(_ sha256: String) -> URLSession {
        URLSession(configuration: .ephemeral, delegate: Pin(sha256: sha256), delegateQueue: nil)
    }

    /// Addresses to try: the one Bonjour finds, then the ones from the QR code.
    private static func candidates(serverId: String, hosts: [String], port: Int) async -> [URL] {
        let found = await Discovery.find(serverId: serverId)
        return (found.map { [$0] } ?? []) + hosts.compactMap { url(host: $0, port: port) }
    }

    static func url(host: String, port: Int) -> URL? {
        let wrapped = host.contains(":") ? "[\(host.replacingOccurrences(of: "%", with: "%25"))]" : host
        return URL(string: "https://\(wrapped):\(port)")
    }
}

private final class Pin: NSObject, URLSessionDelegate {
    let sha256: String
    init(sha256: String) { self.sha256 = sha256.lowercased() }

    func urlSession(_ session: URLSession, didReceive challenge: URLAuthenticationChallenge)
        async -> (URLSession.AuthChallengeDisposition, URLCredential?) {
        guard let trust = challenge.protectionSpace.serverTrust,
              let certificate = (SecTrustCopyCertificateChain(trust) as? [SecCertificate])?.first
        else { return (.cancelAuthenticationChallenge, nil) }
        let hash = SHA256.hash(data: SecCertificateCopyData(certificate) as Data).map { String(format: "%02x", $0) }.joined()
        return hash == sha256 ? (.useCredential, URLCredential(trust: trust)) : (.cancelAuthenticationChallenge, nil)
    }
}

/// One short Bonjour look for `_ostra._tcp` with this server id.
private enum Discovery {
    static func find(serverId: String) async -> URL? {
        await withCheckedContinuation { continuation in
            let queue = DispatchQueue(label: "ostra.discovery")
            let browser = NWBrowser(for: .bonjourWithTXTRecord(type: "_ostra._tcp", domain: nil), using: .tcp)
            var connection: NWConnection?
            var finished = false
            // Everything below runs on `queue`, so `finished` needs no lock.
            func finish(_ url: URL?) {
                guard !finished else { return }
                finished = true
                browser.cancel()
                connection?.cancel()
                continuation.resume(returning: url)
            }
            browser.browseResultsChangedHandler = { results, _ in
                guard connection == nil, let match = results.first(where: {
                    if case let .bonjour(txt) = $0.metadata { return txt["id"] == serverId }
                    return false
                }) else { return }
                // Connecting resolves the service name to an address and port.
                let probe = NWConnection(to: match.endpoint, using: .tcp)
                connection = probe
                probe.stateUpdateHandler = { state in
                    guard case .ready = state, case let .hostPort(host, port) = probe.currentPath?.remoteEndpoint else { return }
                    let name: String
                    switch host {
                    case .ipv4(let address): name = "\(address)".components(separatedBy: "%")[0]
                    case .ipv6(let address): name = "\(address)"
                    case .name(let text, _): name = text
                    @unknown default: return
                    }
                    finish(SyncClient.url(host: name, port: Int(port.rawValue)))
                }
                probe.start(queue: queue)
            }
            browser.start(queue: queue)
            queue.asyncAfter(deadline: .now() + 3) { finish(nil) }
        }
    }
}
