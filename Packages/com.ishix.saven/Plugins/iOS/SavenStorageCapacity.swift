import Foundation

@_cdecl("SavenGetAvailableStorageBytes")
public func savenGetAvailableStorageBytes(_ path: UnsafePointer<CChar>?) -> Int64 {
    guard let path = path else { return -1 }
    let directory = URL(fileURLWithPath: String(cString: path), isDirectory: true)
    guard let values = try? directory.resourceValues(forKeys: [.volumeAvailableCapacityKey]),
          let capacity = values.volumeAvailableCapacity else { return -1 }
    return Int64(capacity)
}
