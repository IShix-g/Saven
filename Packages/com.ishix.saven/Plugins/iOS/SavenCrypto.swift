import CryptoKit
import Darwin
import Foundation
import Security

private let service = "com.ishix.saven.save-key"
private let context = Data("IShix.Saven/AES-GCM/v2".utf8)

private func lookup(_ query: [String: Any]) -> (OSStatus, Data?) {
    var request = query
    request[kSecReturnData as String] = true
    request[kSecMatchLimit as String] = kSecMatchLimitOne
    var item: CFTypeRef?
    let status = SecItemCopyMatching(request as CFDictionary, &item)
    return (status, item as? Data)
}

private func seal(_ plaintext: Data, using key: SymmetricKey) throws -> Data? {
    try AES.GCM.seal(plaintext, using: key, authenticating: context).combined
}

private func open(_ ciphertext: Data, using key: SymmetricKey) throws -> Data {
    let sealed = try AES.GCM.SealedBox(combined: ciphertext)
    return try AES.GCM.open(sealed, using: key, authenticating: context)
}

@_cdecl("SavenTransform")
public func savenTransform(_ alias: UnsafePointer<CChar>, _ bytes: UnsafeRawPointer?,
                           _ length: Int32, _ encrypt: Int32,
                           _ output: UnsafeMutablePointer<UnsafeMutableRawPointer?>,
                           _ outputLength: UnsafeMutablePointer<Int32>) -> Int32 {
    output.pointee = nil
    outputLength.pointee = 0
    guard length >= 0, length == 0 || bytes != nil else { return 3 }
    let input = bytes.map { Data(bytes: $0, count: Int(length)) } ?? Data()
    let query: [String: Any] = [
        kSecClass as String: kSecClassGenericPassword,
        kSecAttrService as String: service,
        kSecAttrAccount as String: String(cString: alias)
    ]

    // DeviceAuth uses the same lookup and device-only accessibility for its own keys.
    // An AES key is stored as Keychain data and is scoped to Saven's separate service.
    var (status, keyData) = lookup(query)
    if status == errSecItemNotFound && encrypt != 0 {
        let generated = SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) }
        var attributes = query
        attributes[kSecValueData as String] = generated
        attributes[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        status = SecItemAdd(attributes as CFDictionary, nil)
        if status == errSecDuplicateItem {
            (status, keyData) = lookup(query)
        } else if status == errSecSuccess {
            keyData = generated
        }
    }
    if status == errSecItemNotFound {
        return 2
    }
    guard status == errSecSuccess, let keyData = keyData, keyData.count == 32 else {
        return 3
    }

    let key = SymmetricKey(data: keyData)
    let result: Data
    do {
        if encrypt != 0 {
            guard let combined = try seal(input, using: key) else { return 3 }
            result = combined
        } else {
            result = try open(input, using: key)
        }
    } catch {
        return encrypt != 0 ? 3 : 1
    }

    guard let count = Int32(exactly: result.count) else { return 3 }
    if count > 0 {
        guard let buffer = malloc(Int(count)) else { return 3 }
        result.copyBytes(to: buffer.assumingMemoryBound(to: UInt8.self), count: Int(count))
        output.pointee = buffer
    }
    outputLength.pointee = count
    return 0
}

@_cdecl("SavenFree")
public func savenFree(_ pointer: UnsafeMutableRawPointer?) {
    free(pointer)
}
