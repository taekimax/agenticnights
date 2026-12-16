import Foundation

@main
enum SessionPolicyTests {
    static func main() {
        for value in [0, 19, 19.999, 20, 21, 100] {
            let supply = Supply.battery(current: value, maximum: 100)
            precondition(supply.low == (value < 20) && supply.permitsPrevention == (value >= 20))
        }
        precondition(Supply.battery(current: 2, maximum: 10) == .battery(20))
        for bad: Double? in [nil, -.infinity, .nan, -1, 101] {
            precondition(Supply.battery(current: bad, maximum: 100) == .unknown)
        }
        precondition(Supply.battery(current: 1, maximum: 0) == .unknown)
        for supply: Supply in [.ac, .battery(20), .battery(19), .unknown] {
            for enabled in [true, false] {
                for external in [true, false] {
                    for available in [true, false] {
                        for keep in [true, false] {
                            let mode = AssertionMode.desired(awake: enabled, supply: supply, sleeping: false,
                                available: available, externalOnly: external, keepDisplay: keep)
                            if !enabled || supply == .battery(19) || supply == .unknown { precondition(mode == .off) }
                            else if available && (keep || !external) { precondition(mode == .systemAndDisplay) }
                            else { precondition(mode == .system) }
                        }
                    }
                }
            }
            precondition(AssertionMode.desired(awake: true, supply: supply, sleeping: true,
                available: true, externalOnly: false, keepDisplay: true) == .off)
        }
        print("PASS: charge boundary, invalid readings, system sleep and display policy matrix")

        var handoff = LowBatteryHandoff()
        handoff.observe(.ac, protected: true)
        handoff.observe(.battery(19), protected: true)
        precondition(handoff.pending)
        handoff.observe(.battery(19), protected: false)
        handoff.observe(.battery(18), protected: true)
        precondition(!handoff.pending)
        handoff.observe(.unknown, protected: true)
        precondition(!handoff.pending && !handoff.supply.permitsPrevention)
        handoff.observe(.battery(20), protected: true)
        handoff.observe(.battery(19), protected: true)
        precondition(handoff.pending)
        handoff.observe(.ac, protected: true)
        precondition(!handoff.pending)
        print("PASS: low battery hands off existing protection once, new protected covers remain available")

        let start = Date(timeIntervalSince1970: 1_000)
        var settings = VeilSettings(intervalMinutes: 5, awake: AwakeSettings(timerEnabled: true, durationMinutes: 6))
        var schedule = VeilSchedule()
        precondition(settings.awake.update(at: start))
        let deadline = settings.awake.expiresAt
        for elapsed in [0, 299, 300, 360] {
            let now = start.addingTimeInterval(Double(elapsed))
            handoff.observe(elapsed == 0 ? .ac : (elapsed == 299 ? .battery(19) : .unknown), protected: false)
            let active = settings.awake.update(at: now)
            precondition(active == (elapsed < 360))
            precondition(settings.awake.expiresAt == (active ? deadline : nil))
            precondition(schedule.tick(now: now, settings: settings, idleSeconds: Double(elapsed)) == (elapsed == 300))
        }
        handoff.observe(.ac, protected: false)
        precondition(!settings.awake.update(at: start.addingTimeInterval(365)))
        print("PASS: blackout countdown runs through low and unknown power, finite expiry is independent")

        var session = SessionPolicy()
        precondition(session.receive(.initialize, console: .open, stamp: 1) == .none)
        precondition(session.receive(.displaySleep, console: .open) == .suspend)
        precondition(session.receive(.sleep, console: .open) == .none && session.sleeping)
        precondition(session.receive(.wake, console: .locked, stamp: 2) == .clear)
        precondition(session.receive(.displayWake, console: .open) == .none && !session.available)
        precondition(session.receive(.unlockNotice, console: .open) == .resume)
        precondition(session.receive(.wake, console: .open, stamp: 2) == .none)
        precondition(session.receive(.wake, console: .open, stamp: 3) == .clearAndResume)
        precondition(session.receive(.sleep, console: .open) == .suspend)
        precondition(session.receive(.wake, console: .open, stamp: 4) == .clearAndResume)
        precondition(session.receive(.displaySleep, console: .open) == .suspend)
        precondition(session.receive(.displayWake, console: .open) == .resume)
        precondition(session.receive(.resign, console: .away) == .suspend)
        precondition(session.receive(.activate, console: .open) == .resume)
        precondition(session.receive(.lockNotice, console: .unknown) == .suspend)
        precondition(session.receive(.unlockNotice, console: .open) == .resume)
        precondition(session.receive(.lockNotice, console: .locked) == .clear)
        precondition(session.receive(.unlockNotice, console: .open) == .resume)
        precondition(session.receive(.unlockNotice, console: .open) == .none)
        precondition(session.receive(.lockNotice, console: .locked) == .clear)
        precondition(session.receive(.unlockNotice, console: .locked) == .none)
        precondition(session.receive(.reconcile, console: .open) == .resume)
        precondition(session.receive(.lockNotice, console: .unknown) == .suspend)
        precondition(session.receive(.reconcile, console: .locked) == .clear)
        precondition(session.receive(.activate, console: .open) == .resume)
        print("PASS: overlapping sleep, wake, duplicate and missed events, native lock and session switching")
    }
}
