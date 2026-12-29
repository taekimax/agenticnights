import AppKit

enum StatusIcon {
    static let normal = make(update: false)
    static let available = make(update: true)

    private static func make(update: Bool) -> NSImage {
        let image = NSImage(size: NSSize(width: 18, height: 18), flipped: false) { _ in
            NSColor.black.set()
            func star(_ x: CGFloat, _ y: CGFloat, radius r: CGFloat, tilt: CGFloat) {
                let path = NSBezierPath()
                path.move(to: NSPoint(x: x + tilt, y: y + r))
                for (dx, dy): (CGFloat, CGFloat) in [(r, 0), (-tilt, -r), (-r, 0), (tilt, r)] {
                    let start = path.currentPoint
                    let end = NSPoint(x: x + dx, y: y + dy)
                    func control(_ p: NSPoint) -> NSPoint {
                        NSPoint(x: x + (p.x - x) * 0.29, y: y + (p.y - y) * 0.29)
                    }
                    path.curve(to: end, controlPoint1: control(start), controlPoint2: control(end))
                }
                path.close()
                path.lineJoinStyle = .round
                path.lineWidth = 1
                path.fill()
                path.stroke()
            }
            star(8.5, 9, radius: 7.5, tilt: 1.4)
            star(15, 15, radius: 2.3, tilt: 0)
            let cross = NSBezierPath()
            cross.move(to: NSPoint(x: 1, y: 2.5))
            cross.line(to: NSPoint(x: 4, y: 2.5))
            cross.move(to: NSPoint(x: 2.5, y: 1))
            cross.line(to: NSPoint(x: 2.5, y: 4))
            cross.lineCapStyle = .round
            cross.stroke()
            if update {
                NSBezierPath(ovalIn: NSRect(x: 13, y: 0.5, width: 4.5, height: 4.5)).fill()
            }
            return true
        }
        image.isTemplate = true
        image.accessibilityDescription = "agenticnights"
        return image
    }
}
