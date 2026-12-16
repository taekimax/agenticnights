import Foundation

@main
enum UpdateHistoryTests {
    static func main() {
        let suite = "UpdateHistoryTests." + UUID().uuidString
        let prefs = UserDefaults(suiteName: suite)!
        defer { prefs.removePersistentDomain(forName: suite) }
        let now = Date(timeIntervalSince1970: 1_700_000_000)
        for old in [nil, false, true] as [Bool?] {
            prefs.removePersistentDomain(forName: suite)
            prefs.set(old, forKey: "SUEnableAutomaticChecks")
            let history = UpdateHistory(defaults: prefs, build: "22")
            precondition(history.automaticallyChecks == (old ?? true))
            precondition(prefs.object(forKey: "SUEnableAutomaticChecks") == nil)
            history.automaticallyChecks = false
            precondition(history.delay(now: now) == nil)
            let restarted = UpdateHistory(defaults: prefs, build: "22")
            precondition(!restarted.automaticallyChecks)
            restarted.automaticallyChecks = true
            precondition(restarted.delay(now: now) == 0)
            restarted.record(available: "2.5", now: now)
            precondition(restarted.delay(now: now) == 86400)
            precondition(restarted.delay(now: now.addingTimeInterval(86400)) == 0)
            precondition(restarted.delay(now: now, failed: true) == 3600)
            precondition(restarted.lastSuccess == now && restarted.availableVersion == "2.5")
            let next = UpdateHistory(defaults: prefs, build: "23")
            precondition(next.lastSuccess == nil && next.availableVersion == nil)
            next.record(available: nil, now: now)
            precondition(next.lastSuccess == now && next.availableVersion == nil)
        }
        print("PASS update preferences, check intervals, retry, cache and installed build changes")
    }
}
