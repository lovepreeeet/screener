import Foundation

/// Little-endian binary input encoder matching shared/protocol/datachannel-v1.md (opcodes 0x01..0x07).
public enum BinaryInputCodec {
    public static let version: UInt8 = 1

    public static let flagMove: UInt16 = 1 << 0
    public static let flagDown: UInt16 = 1 << 1
    public static let flagUp: UInt16 = 1 << 2
    public static let flagCancel: UInt16 = 1 << 3

    public static let btnNone: UInt8 = 0
    public static let btnLeft: UInt8 = 1
    public static let btnRight: UInt8 = 2
    public static let btnMiddle: UInt8 = 3

    public static let actionUp: UInt8 = 0
    public static let actionDown: UInt8 = 1
    public static let actionClick: UInt8 = 2
    public static let actionDoubleClick: UInt8 = 3

    public static func pointerAbs(flags: UInt16, button: UInt8, nx: Float, ny: Float) -> Data {
        var data = Data(capacity: 16)
        data.append(version)
        data.append(0x01)
        data.appendLE(flags)
        data.append(button)
        data.append(contentsOf: [0, 0, 0])
        data.appendLE(max(0, min(1, nx)))
        data.appendLE(max(0, min(1, ny)))
        return data
    }

    public static func pointerRel(dx: Float, dy: Float) -> Data {
        var data = Data(capacity: 12)
        data.append(version)
        data.append(0x02)
        data.appendLE(UInt16(0))
        data.appendLE(max(-2000, min(2000, dx)))
        data.appendLE(max(-2000, min(2000, dy)))
        return data
    }

    public static func mouseButton(button: UInt8, action: UInt8) -> Data {
        var data = Data(capacity: 8)
        data.append(version)
        data.append(0x03)
        data.appendLE(UInt16(0))
        data.append(button)
        data.append(action)
        data.appendLE(UInt16(0))
        return data
    }

    public static func wheelScroll(deltaX: Float, deltaY: Float) -> Data {
        var data = Data(capacity: 12)
        data.append(version)
        data.append(0x04)
        data.appendLE(UInt16(0))
        data.appendLE(max(-1200, min(1200, deltaX)))
        data.appendLE(max(-1200, min(1200, deltaY)))
        return data
    }

    public static func keyScancode(scanCode: UInt16, isExtended: Bool, isDown: Bool, modifiers: UInt8 = 0) -> Data {
        var data = Data(capacity: 8)
        data.append(version)
        data.append(0x05)
        data.appendLE(UInt16(isExtended ? 1 : 0))
        data.appendLE(scanCode)
        data.append(isDown ? 1 : 0)
        data.append(modifiers)
        return data
    }

    public static func keyUnicode(_ text: String) -> Data? {
        guard let utf8 = text.data(using: .utf8), !utf8.isEmpty, utf8.count <= 256 else { return nil }
        var data = Data(capacity: 6 + utf8.count)
        data.append(version)
        data.append(0x06)
        data.appendLE(UInt16(0))
        data.appendLE(UInt16(utf8.count))
        data.append(utf8)
        return data
    }

    public static func releaseAll() -> Data {
        Data([version, 0x07, 0, 0])
    }
}

private extension Data {
    mutating func appendLE(_ value: UInt16) {
        var v = value.littleEndian
        Swift.withUnsafeBytes(of: &v) { append(contentsOf: $0) }
    }

    mutating func appendLE(_ value: Float) {
        var bits = value.bitPattern.littleEndian
        Swift.withUnsafeBytes(of: &bits) { append(contentsOf: $0) }
    }
}
