import Darwin
import Foundation

/// Only the user can confirm that macOS setup is finished. A restart or a
/// timer must not clear the hold on a build they have not yet acknowledged.
struct BlackoutStartupGate {
    private(set) var isPaused: Bool

    init(currentBuild: String?, acknowledgedBuild: String?) {
        isPaused = currentBuild == nil || currentBuild != acknowledgedBuild
    }

    mutating func acknowledge() { isPaused = false }

    static func currentBuild() -> String? {
        var size = 0
        guard sysctlbyname("kern.osversion", nil, &size, nil, 0) == 0, size > 1 else { return nil }
        var bytes = [CChar](repeating: 0, count: size)
        guard sysctlbyname("kern.osversion", &bytes, &size, nil, 0) == 0 else { return nil }
        let value = String(cString: bytes)
        return value.isEmpty ? nil : value
    }
}
