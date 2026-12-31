import Foundation

public struct NormalizedPoint: Equatable {
    public let inside: Bool
    public let nx: Double
    public let ny: Double

    public init(inside: Bool, nx: Double = 0, ny: Double = 0) {
        self.inside = inside
        self.nx = nx
        self.ny = ny
    }
}

/// Pure Swift implementation matching shared/protocol/coordinate-mapping.md
/// and verified against shared/schemas/coordinate-vectors.json.
public enum ViewportCoordinateMapper {
    public static func mobileToNormalized(
        viewW: Double,
        viewH: Double,
        streamW: Double,
        streamH: Double,
        zoom: Double,
        panX: Double,
        panY: Double,
        touchX: Double,
        touchY: Double
    ) -> NormalizedPoint {
        guard viewW > 0, viewH > 0, streamW > 0, streamH > 0, zoom > 0 else {
            return NormalizedPoint(inside: false)
        }
        let fitScale = min(viewW / streamW, viewH / streamH)
        let imgW = streamW * fitScale
        let imgH = streamH * fitScale
        let originX = (viewW - imgW) / 2.0
        let originY = (viewH - imgH) / 2.0

        let centerX = viewW / 2.0
        let centerY = viewH / 2.0

        let unzoomedX = (touchX - centerX - panX) / zoom + centerX
        let unzoomedY = (touchY - centerY - panY) / zoom + centerY

        let nx = (unzoomedX - originX) / imgW
        let ny = (unzoomedY - originY) / imgH

        let inside = nx >= 0.0 && nx <= 1.0 && ny >= 0.0 && ny <= 1.0
        return inside ? NormalizedPoint(inside: true, nx: nx, ny: ny) : NormalizedPoint(inside: false)
    }
}
