import CoreGraphics
import Foundation

enum ConsoleState {
    case open, away, locked, unknown

    static func current() -> Self {
        guard let info = CGSessionCopyCurrentDictionary() as? [String: Any],
              let console = info[kCGSessionOnConsoleKey as String] as? Bool else { return .unknown }
        guard console, info[kCGSessionLoginDoneKey as String] as? Bool != false else { return .away }
        // This undocumented flag is affirmative evidence only. A missing flag
        // cannot by itself authenticate a pending protected blackout.
        if info["CGSSessionScreenIsLocked"] as? Bool == true { return .locked }
        return .open
    }
}

struct SessionPolicy {
    enum Event {
        case initialize, sleep, wake, displaySleep, displayWake, resign, activate
        case lockNotice, unlockNotice, reconcile
    }
    enum Action: Equatable { case none, suspend, clear, resume, clearAndResume }

    private(set) var sleeping = false
    private(set) var displaySleeping = false
    private(set) var active = true
    private(set) var locked = false
    private var wakeStamp: UInt64?
    private var confirmedLock = false
    private var unlockPending = false
    var available: Bool { active && !sleeping && !displaySleeping && !locked }

    /// NSWorkspace may deliver both display and system wake. A second system
    /// callback for the same kernel wake must not clear a newly started cover.
    static func lastWake() -> UInt64? {
        var value = timeval()
        var size = MemoryLayout<timeval>.size
        guard sysctlbyname("kern.waketime", &value, &size, nil, 0) == 0,
              value.tv_sec > 0 else { return nil }
        return UInt64(value.tv_sec) * 1_000_000 + UInt64(value.tv_usec)
    }

    mutating func receive(_ event: Event, console: ConsoleState, stamp: UInt64? = nil) -> Action {
        let wasAvailable = available
        var clear = false
        switch event {
        case .initialize:
            wakeStamp = stamp
            active = console == .open || console == .locked
        case .sleep: sleeping = true
        case .wake:
            clear = sleeping || (stamp != nil && stamp != wakeStamp)
            sleeping = false
            wakeStamp = stamp ?? wakeStamp
        case .displaySleep: displaySleeping = true
        case .displayWake: displaySleeping = false
        case .resign: active = false
        case .activate: active = true
        case .lockNotice:
            locked = true
            unlockPending = false
        case .unlockNotice: unlockPending = true
        case .reconcile: break
        }
        if console == .locked {
            locked = true
            clear = clear || !confirmedLock
            confirmedLock = true
        } else if console == .open && (unlockPending || event == .activate || event == .wake) {
            locked = false
            confirmedLock = false
            unlockPending = false
            active = true
        }
        if clear { return available ? .clearAndResume : .clear }
        if available != wasAvailable { return available ? .resume : .suspend }
        return .none
    }
}

enum NativeLock {
    enum Result { case accepted, unavailable, failed }

    static func request() -> Result {
        guard ConsoleState.current() == .open else { return .failed }
        let path = "/System/Library/PrivateFrameworks/login.framework/Versions/Current/login"
        guard let library = dlopen(path, RTLD_LAZY) else { return .unavailable }
        defer { dlclose(library) }
        guard let symbol = dlsym(library, "SACLockScreenImmediate") else { return .unavailable }
        let lock = unsafeBitCast(symbol, to: (@convention(c) () -> Int32).self)
        return lock() == 0 ? .accepted : .failed
    }
}
