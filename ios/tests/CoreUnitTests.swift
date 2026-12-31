import XCTest
import CryptoKit
@testable import PCTouch

final class CoreUnitTests: XCTestCase {
    func testCoordinateMapperLetterboxAndZoom() {
        let topBar = ViewportCoordinateMapper.mobileToNormalized(
            viewW: 1080, viewH: 2400, streamW: 1920, streamH: 1080,
            zoom: 1, panX: 0, panY: 0, touchX: 540, touchY: 200
        )
        XCTAssertFalse(topBar.inside)

        let center = ViewportCoordinateMapper.mobileToNormalized(
            viewW: 1080, viewH: 2400, streamW: 1920, streamH: 1080,
            zoom: 1, panX: 0, panY: 0, touchX: 540, touchY: 1200
        )
        XCTAssertTrue(center.inside)
        XCTAssertEqual(center.nx, 0.5, accuracy: 1e-6)
        XCTAssertEqual(center.ny, 0.5, accuracy: 1e-6)

        let zoomed = ViewportCoordinateMapper.mobileToNormalized(
            viewW: 1920, viewH: 1080, streamW: 1920, streamH: 1080,
            zoom: 2, panX: 480, panY: -270, touchX: 1440, touchY: 270
        )
        XCTAssertTrue(zoomed.inside)
        XCTAssertEqual(zoomed.nx, 0.5, accuracy: 1e-6)
        XCTAssertEqual(zoomed.ny, 0.5, accuracy: 1e-6)
    }

    func testBinaryInputCodecFrameSizes() {
        let abs = BinaryInputCodec.pointerAbs(flags: BinaryInputCodec.flagDown, button: BinaryInputCodec.btnLeft, nx: 0.25, ny: 0.75)
        XCTAssertEqual(abs.count, 16)
        XCTAssertEqual(abs[0], 1)
        XCTAssertEqual(abs[1], 0x01)

        let rel = BinaryInputCodec.pointerRel(dx: 12, dy: -8)
        XCTAssertEqual(rel.count, 12)
        XCTAssertEqual(rel[1], 0x02)

        let uni = BinaryInputCodec.keyUnicode("hi")
        XCTAssertEqual(uni?.count, 8)
        XCTAssertEqual(uni?[1], 0x06)

        XCTAssertEqual(BinaryInputCodec.releaseAll(), Data([1, 0x07, 0, 0]))
    }

    func testCryptoKitP256P1363RoundTrip() throws {
        let store = DeviceIdentityStore()
        let msg = Data("pctouch-ios-auth-v1".utf8)
        let sig = try store.signP1363(msg)
        XCTAssertTrue(store.verifyPcSignatureP1363(
            pcPubKeySpkiBase64: store.publicKeySpkiBase64,
            data: msg,
            sigP1363Base64: sig
        ))
        XCTAssertFalse(store.verifyPcSignatureP1363(
            pcPubKeySpkiBase64: store.publicKeySpkiBase64,
            data: Data("tampered".utf8),
            sigP1363Base64: sig
        ))
    }
}
