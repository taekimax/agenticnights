import Foundation

enum Supply: Equatable {
    case ac, battery(Int), unknown

    static func battery(current: Double?, maximum: Double?) -> Supply {
        guard let current, let maximum, maximum.isFinite, maximum > 0,
              current.isFinite, current >= 0, current <= maximum else { return .unknown }
        return .battery(Int((current / maximum * 100).rounded(.down)))
    }

    var low: Bool {
        if case .battery(let percent) = self { return percent < 20 }
        return false
    }

    var permitsPrevention: Bool { self != .unknown && !low }
}

enum AssertionMode {
    case off, system, systemAndDisplay

    static func desired(awake: Bool, supply: Supply, sleeping: Bool, available: Bool,
                        externalOnly: Bool, keepDisplay: Bool) -> Self {
        guard awake, supply.permitsPrevention, !sleeping else { return .off }
        return available && (!externalOnly || keepDisplay) ? .systemAndDisplay : .system
    }
}

/// Only crossing into low power with protection already active starts a handoff.
/// Repeated low readings cannot lock a subsequently started blackout.
struct LowBatteryHandoff {
    private(set) var supply = Supply.unknown
    private(set) var pending = false

    mutating func observe(_ next: Supply, protected: Bool) {
        if !protected || !next.low { pending = false }
        else if !supply.low { pending = true }
        supply = next
    }

    mutating func cancel() { pending = false }
}
