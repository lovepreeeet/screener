import Foundation
import Darwin

public struct DiscoveredPc: Identifiable, Equatable {
    public var id: String { pcId }
    public let pcId: String
    public let pcName: String
    public let certFp: String
    public let lanUrls: [String]
}

/// Offline LAN discovery via UDP broadcast probe on port 41953 (matches Windows LanDiscoveryService).
public enum LanDiscoveryClient {
    private static let discoveryPort: UInt16 = 41953
    private static let probeText = "PCTOUCH_DISCOVER_V1"

    public static func discover(timeoutSeconds: Double = 1.5, completion: @escaping ([DiscoveredPc]) -> Void) {
        DispatchQueue.global(qos: .userInitiated).async {
            var found: [String: DiscoveredPc] = [:]
            let fd = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP)
            guard fd >= 0 else {
                DispatchQueue.main.async { completion([]) }
                return
            }
            defer { close(fd) }

            var broadcast: Int32 = 1
            setsockopt(fd, SOL_SOCKET, SO_BROADCAST, &broadcast, socklen_t(MemoryLayout<Int32>.size))

            var tv = timeval(tv_sec: 0, tv_usec: 400_000)
            setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &tv, socklen_t(MemoryLayout<timeval>.size))

            var dest = sockaddr_in()
            dest.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
            dest.sin_family = sa_family_t(AF_INET)
            dest.sin_port = discoveryPort.bigEndian
            dest.sin_addr = in_addr(s_addr: INADDR_BROADCAST)

            let probeBytes = Array(probeText.utf8)
            _ = probeBytes.withUnsafeBytes { raw in
                withUnsafePointer(to: &dest) { ptr in
                    ptr.withMemoryRebound(to: sockaddr.self, capacity: 1) { sa in
                        sendto(fd, raw.baseAddress, raw.count, 0, sa, socklen_t(MemoryLayout<sockaddr_in>.size))
                    }
                }
            }

            let deadline = Date().addingTimeInterval(timeoutSeconds)
            var buffer = [UInt8](repeating: 0, count: 4096)
            while Date() < deadline {
                let n = recv(fd, &buffer, buffer.count, 0)
                if n <= 0 { continue }
                let data = Data(buffer.prefix(n))
                guard let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                      let pcId = obj["pcId"] as? String,
                      let pcName = obj["pcName"] as? String,
                      let certFp = obj["certFp"] as? String,
                      let lanUrls = obj["lanUrls"] as? [String] else { continue }
                found[pcId] = DiscoveredPc(pcId: pcId, pcName: pcName, certFp: certFp, lanUrls: lanUrls)
            }

            let results = Array(found.values).sorted { $0.pcName < $1.pcName }
            DispatchQueue.main.async { completion(results) }
        }
    }
}
