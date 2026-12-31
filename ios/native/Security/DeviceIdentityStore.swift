import Foundation
import CryptoKit
import Security

public struct PairedPc: Codable, Identifiable, Equatable {
    public var id: String { pcId }
    public let pcId: String
    public let pcName: String
    public let pairedDeviceId: String
    public let pcPubKeySpkiBase64: String
    public let certFingerprint: String
    public let lanUrls: [String]
    public let remoteUrl: String?
}

/// Manages ECDSA P-256 device identity in Keychain (CryptoKit P256.Signing)
/// and pinned SHA-256 LAN TLS certificate verification.
public final class DeviceIdentityStore {
    private let keyTag = "com.pctouch.device.p256.key"
    private let pcsDefaultsKey = "pctouch_paired_pcs_v1"
    private let privateKey: P256.Signing.PrivateKey

    public init() {
        if let existing = Self.loadPrivateKeyFromKeychain(account: keyTag),
           let key = try? P256.Signing.PrivateKey(rawRepresentation: existing) {
            self.privateKey = key
        } else {
            let fresh = P256.Signing.PrivateKey()
            Self.savePrivateKeyToKeychain(account: keyTag, data: fresh.rawRepresentation)
            self.privateKey = fresh
        }
    }

    /// Exports SubjectPublicKeyInfo (DER) base64 matching Windows CNG & Android Keystore.
    public var publicKeySpkiBase64: String {
        privateKey.publicKey.derRepresentation.base64EncodedString()
    }

    /// Returns IEEE P1363 raw 64-byte (r || s) base64 signature matching Windows CNG.
    public func signP1363(_ data: Data) throws -> String {
        let sig = try privateKey.signature(for: data)
        return sig.rawRepresentation.base64EncodedString()
    }

    public func verifyPcSignatureP1363(pcPubKeySpkiBase64: String, data: Data, sigP1363Base64: String) -> Bool {
        guard let spki = Data(base64Encoded: pcPubKeySpkiBase64),
              let rawSig = Data(base64Encoded: sigP1363Base64),
              let pubKey = try? P256.Signing.PublicKey(derRepresentation: spki),
              let sig = try? P256.Signing.ECDSASignature(rawRepresentation: rawSig) else {
            return false
        }
        return pubKey.isValidSignature(sig, for: data)
    }

    public func loadPairedPcs() -> [PairedPc] {
        guard let raw = UserDefaults.standard.data(forKey: pcsDefaultsKey),
              let pcs = try? JSONDecoder().decode([PairedPc].self, from: raw) else {
            return []
        }
        return pcs
    }

    public func savePairedPc(_ pc: PairedPc) {
        var list = loadPairedPcs().filter { $0.pcId != pc.pcId }
        list.append(pc)
        if let raw = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(raw, forKey: pcsDefaultsKey)
        }
    }

    public func removePairedPc(pcId: String) {
        let list = loadPairedPcs().filter { $0.pcId != pcId }
        if let raw = try? JSONEncoder().encode(list) {
            UserDefaults.standard.set(raw, forKey: pcsDefaultsKey)
        }
    }

    public static func sha256Hex(_ data: Data) -> String {
        SHA256.hash(data: data).map { String(format: "%02X", $0) }.joined()
    }

    private static func savePrivateKeyToKeychain(account: String, data: Data) {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrAccount as String: account,
            kSecValueData as String: data,
            kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        ]
        SecItemDelete(query as CFDictionary)
        SecItemAdd(query as CFDictionary, nil)
    }

    private static func loadPrivateKeyFromKeychain(account: String) -> Data? {
        let query: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrAccount as String: account,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne
        ]
        var item: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &item) == errSecSuccess else { return nil }
        return item as? Data
    }
}
