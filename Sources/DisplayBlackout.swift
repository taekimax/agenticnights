import CoreGraphics
import ColorSync
import Foundation

// Gamma blackout follows Curtain's HostBlackout and RustDesk's macOS privacy
// mode: darken the physical output without covering the captured desktop.
// Preserve the exact original ramps rather than resetting the ColorSync profile.
// Reference: github.com/acamarata/curtain, MIT, Copyright (c) 2026 Aric Camarata.
// API success cannot prove that a physical panel is black; verify each setup.
final class DisplayBlackout {
    struct Failure: LocalizedError {
        let message: String
        var errorDescription: String? { message }
    }

    struct Ramp {
        let red: [CGGammaValue]
        let green: [CGGammaValue]
        let blue: [CGGammaValue]

        func restore(to display: CGDirectDisplayID) -> CGError {
            CGSetDisplayTransferByTable(display, UInt32(red.count), red, green, blue)
        }
    }

    struct Backend {
        let displays: () throws -> [(String, CGDirectDisplayID)]
        let read: (CGDirectDisplayID) throws -> Ramp
        let blacken: (CGDirectDisplayID) throws -> Void
        let restore: (Ramp, CGDirectDisplayID) -> CGError
    }

    private let backend: Backend

    init(backend: Backend = Backend(displays: DisplayBlackout.onlineDisplays,
        read: DisplayBlackout.readRamp, blacken: DisplayBlackout.blacken,
        restore: { $0.restore(to: $1) })) {
        self.backend = backend
    }

    // UUIDs survive display-ID changes when a monitor reconnects during a session.
    private var originals: [String: Ramp] = [:]
    private(set) var isActive = false

    /// Lifecycle methods are called on the main thread by the cover controller.
    func begin() throws {
        guard !isActive else { return }
        let errors = end()
        guard errors.isEmpty else { throw Failure(message: errors.joined(separator: "; ")) }
        isActive = true
        do {
            try refresh()
        } catch {
            let restorationErrors = end()
            if !restorationErrors.isEmpty {
                throw Failure(message: "\(error.localizedDescription) Restore: \(restorationErrors.joined(separator: "; "))")
            }
            throw error
        }
    }

    /// Reconcile newly connected displays before blackening any new output.
    /// Call after display/wake notifications and their bounded retries; macOS may reset ramps.
    func refresh() throws {
        guard isActive else { return }
        let displays = try backend.displays()
        guard !displays.isEmpty else { throw Failure(message: "No active display is available.") }
        for (uuid, display) in displays where originals[uuid] == nil {
            originals[uuid] = try backend.read(display)
        }
        for (_, display) in displays { try backend.blacken(display) }
    }

    /// Restore gamma behind the already ordered authentication backdrops.
    /// Retain original ramps so cancellation can reapply blackout directly.
    func illuminateAuthentication() throws {
        guard isActive else { return }
        for (uuid, display) in try backend.displays() {
            guard let ramp = originals[uuid] else {
                throw Failure(message: "Display changed during authentication setup.")
            }
            let result = backend.restore(ramp, display)
            guard result == .success else { throw Self.failure("Restore", display, result) }
        }
    }

    /// Restore each connected output independently. Keep failed originals for
    /// retries; never blacken a restored display if another restore fails.
    @discardableResult
    func end() -> [String] {
        isActive = false
        guard !originals.isEmpty else { return [] }
        var errors: [String] = []
        do {
            let displays = try backend.displays()
            let connected = Set(displays.map { $0.0 })
            for (uuid, display) in displays {
                guard let ramp = originals[uuid] else { continue }
                let result = backend.restore(ramp, display)
                if result == .success { originals.removeValue(forKey: uuid) }
                else { errors.append(Self.failure("Restore", display, result).message) }
            }
            // macOS owns a disconnected display's next connection configuration.
            originals = originals.filter { connected.contains($0.key) }
        } catch {
            errors.append(error.localizedDescription)
        }
        return errors
    }

    private static func onlineDisplays() throws -> [(String, CGDirectDisplayID)] {
        var count: UInt32 = 0
        var result = CGGetActiveDisplayList(0, nil, &count)
        guard result == .success else { throw Failure(message: "Cannot enumerate displays (\(result.rawValue)).") }
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count))
        result = CGGetActiveDisplayList(count, &ids, &count)
        guard result == .success else { throw Failure(message: "Cannot enumerate displays (\(result.rawValue)).") }
        return try ids.prefix(Int(count)).map { display in
            guard let uuid = CGDisplayCreateUUIDFromDisplayID(display)?.takeRetainedValue() else {
                throw Failure(message: "Cannot identify display \(display).")
            }
            return (CFUUIDCreateString(nil, uuid) as String, display)
        }
    }

    private static func readRamp(_ display: CGDirectDisplayID) throws -> Ramp {
        let capacity = CGDisplayGammaTableCapacity(display)
        guard capacity > 0 else { throw Failure(message: "Display \(display) does not expose gamma tables.") }
        var red = [CGGammaValue](repeating: 0, count: Int(capacity))
        var green = red
        var blue = red
        var count: UInt32 = 0
        let result = CGGetDisplayTransferByTable(display, capacity, &red, &green, &blue, &count)
        guard result == .success, count > 0, count <= capacity else {
            throw failure("Read gamma", display, result)
        }
        return Ramp(red: Array(red.prefix(Int(count))), green: Array(green.prefix(Int(count))),
                    blue: Array(blue.prefix(Int(count))))
    }

    private static func blacken(_ display: CGDirectDisplayID) throws {
        let capacity = CGDisplayGammaTableCapacity(display)
        guard capacity > 0 else { throw Failure(message: "Display \(display) does not expose gamma tables.") }
        let zeros = [CGGammaValue](repeating: 0, count: Int(capacity))
        let result = CGSetDisplayTransferByTable(display, capacity, zeros, zeros, zeros)
        guard result == .success else { throw failure("Blackout", display, result) }
    }

    private static func failure(_ operation: String, _ display: CGDirectDisplayID, _ result: CGError) -> Failure {
        Failure(message: "\(operation) failed for display \(display) (\(result.rawValue)).")
    }

    deinit { end() }
}
