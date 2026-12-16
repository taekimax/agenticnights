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

    struct Ramp: Equatable {
        let red: [CGGammaValue]
        let green: [CGGammaValue]
        let blue: [CGGammaValue]

        var isBlack: Bool {
            !red.isEmpty && red.allSatisfy { $0 == 0 } && green.allSatisfy { $0 == 0 } && blue.allSatisfy { $0 == 0 }
        }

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
    // A saved ramp may already be visible behind a prompt. Only touched
    // outputs that still carry our black ramp need a final write.
    private var dark = Set<String>()
    private(set) var isActive = false
    var needsRestore: Bool { !isActive && !dark.isEmpty }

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
        var targets: [(String, CGDirectDisplayID)] = []
        for (uuid, display) in displays {
            let seen = try backend.read(display)
            if seen.isBlack && dark.contains(uuid) { continue }
            // A newer non-black ramp (e.g. a new profile) supersedes the old original.
            if !seen.isBlack || originals[uuid] == nil { originals[uuid] = seen }
            targets.append((uuid, display))
        }
        for (uuid, display) in targets {
            dark.insert(uuid) // A failing write may still have changed the output.
            try backend.blacken(display)
        }
    }

    /// Illuminate behind the prompt without losing the original on cancellation.
    func illuminateAuthentication() throws {
        guard isActive else { return }
        let displays = try backend.displays()
        guard !displays.isEmpty else { throw Failure(message: "No display for authentication.") }
        for (uuid, display) in displays {
            guard originals[uuid] != nil else { throw Failure(message: "Display changed during authentication setup.") }
            try restore(uuid, display)
        }
    }

    private func restore(_ uuid: String, _ display: CGDirectDisplayID) throws {
        guard dark.contains(uuid), let ramp = originals[uuid] else { return }
        let seen = try backend.read(display)
        // Never replay a stale original over a newer ColorSync or user setting.
        if seen.isBlack && seen != ramp {
            let result = backend.restore(ramp, display)
            if result != .success {
                // The next attempt reads back first, including after a partial write.
                throw Self.failure("Restore", display, result)
            }
        }
        dark.remove(uuid)
    }

    /// Keep failed or absent outputs for a bounded retry or a later reconnect.
    /// An absent display does not prevent the others from starting another cover.
    @discardableResult
    func end() -> [String] {
        isActive = false
        originals = originals.filter { dark.contains($0.key) }
        guard !dark.isEmpty else { return [] }
        var errors: [String] = []
        do {
            for (uuid, display) in try backend.displays() where dark.contains(uuid) {
                do {
                    try restore(uuid, display)
                    originals.removeValue(forKey: uuid)
                } catch { errors.append(error.localizedDescription) }
            }
        } catch { errors.append(error.localizedDescription) }
        return errors
    }

    private static func onlineDisplays() throws -> [(String, CGDirectDisplayID)] {
        var count: UInt32 = 0
        var result = CGGetActiveDisplayList(0, nil, &count)
        guard result == .success else { throw Failure(message: "Cannot enumerate displays (\(result.rawValue)).") }
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count) + 1)
        result = CGGetActiveDisplayList(UInt32(ids.count), &ids, &count)
        guard count < ids.count else { throw Failure(message: "Display layout changed during enumeration.") }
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
