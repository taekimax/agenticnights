import Foundation

/// The app schedules information-only checks. Sparkle's own scheduler can show UI.
struct UpdateHistory {
    private let defaults: UserDefaults
    private let build: String
    private let preference = "checkForUpdatesAutomatically"
    private let result = "lastSuccessfulUpdateCheck"

    init(defaults: UserDefaults, build: String) {
        self.defaults = defaults
        self.build = build
        if defaults.object(forKey: preference) == nil {
            automaticallyChecks = defaults.object(forKey: "SUEnableAutomaticChecks") as? Bool ?? true
        }
        // The bundle disables Sparkle's scheduler. Remove any old explicit override.
        defaults.removeObject(forKey: "SUEnableAutomaticChecks")
        if defaults.dictionary(forKey: result)?["build"] as? String != build {
            defaults.removeObject(forKey: result)
        }
    }

    var automaticallyChecks: Bool {
        get { defaults.bool(forKey: preference) }
        nonmutating set { defaults.set(newValue, forKey: preference) }
    }

    var lastSuccess: Date? { defaults.dictionary(forKey: result)?["date"] as? Date }
    var availableVersion: String? { defaults.dictionary(forKey: result)?["available"] as? String }

    func record(available: String?, now: Date = Date()) {
        var info: [String: Any] = ["build": build, "date": now]
        info["available"] = available
        defaults.set(info, forKey: result)
    }

    func delay(now: Date = Date(), failed: Bool = false) -> TimeInterval? {
        guard automaticallyChecks else { return nil }
        if failed { return 3600 }
        guard let lastSuccess, lastSuccess <= now else { return 0 }
        return max(0, 86400 - now.timeIntervalSince(lastSuccess))
    }
}
