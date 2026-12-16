// The process-lifetime caffeinate approach is adapted from KeepingYouAwake.
// Copyright (c) 2014 - present Marcel Dierkes. MIT; see THIRD_PARTY_NOTICES.md.
import Foundation

final class SleepPrevention {
    private struct Configuration: Equatable {
        let keepDisplayOn: Bool
        let deadline: Date?
        let pendingDuration: Int?
    }

    private var process: Process?
    private var configuration: Configuration?
    private var stopping = false
    var onExit: (() -> Void)?
    var holdsDisplay: Bool { isRunning && configuration?.keepDisplayOn == true }
    private(set) var lastError: String?

    var isRunning: Bool { process?.isRunning == true }
    var processIdentifier: Int32? { isRunning ? process?.processIdentifier : nil }

    /// The parent PID bounds every assertion; a finite timer also bounds its
    /// lifetime independently if the app's expiry callback runs late.
    static func arguments(
        settings: AwakeSettings,
        now: Date = Date(),
        parentPID: Int32 = ProcessInfo.processInfo.processIdentifier
    ) -> [String]? {
        let settings = settings.validated()
        guard settings.isActive(at: now) else { return nil }
        var result = [settings.keepDisplayOn ? "-di" : "-i", "-w", String(parentPID)]
        if settings.timerEnabled {
            let remaining = settings.expiresAt?.timeIntervalSince(now) ?? TimeInterval(settings.durationMinutes * 60)
            guard remaining.isFinite, remaining > 0, remaining < TimeInterval(Int.max) else { return nil }
            result += ["-t", String(Int(ceil(remaining)))]
        }
        return result
    }

    func start(settings: AwakeSettings, now: Date = Date()) {
        guard let arguments = Self.arguments(settings: settings, now: now) else {
            stop()
            return
        }
        let desired = Configuration(
            keepDisplayOn: settings.keepDisplayOn,
            deadline: settings.timerEnabled ? settings.expiresAt : nil,
            pendingDuration: settings.timerEnabled && settings.expiresAt == nil ? settings.validated().durationMinutes : nil
        )
        if isRunning {
            if configuration != desired { stop() }
            return // termination callback reconciles the latest settings
        }
        stopping = false
        let task = Process()
        task.executableURL = URL(fileURLWithPath: "/usr/bin/caffeinate")
        task.arguments = arguments
        task.terminationHandler = { [weak self] child in
            DispatchQueue.main.async {
                guard let self, self.process === child else { return }
                self.process = nil
                self.configuration = nil
                let expected = self.stopping
                self.stopping = false
                if expected { self.onExit?() }
                else {
                    // Avoid a tight restart loop if caffeinate exits immediately.
                    self.lastError = "caffeinate (\(child.terminationStatus))"
                    DispatchQueue.main.asyncAfter(deadline: .now() + 1) { [weak self] in
                        guard let self, self.process == nil, self.lastError != nil else { return }
                        self.onExit?()
                    }
                }
            }
        }
        do {
            try task.run()
            process = task
            configuration = desired
            lastError = nil
        } catch {
            lastError = error.localizedDescription
        }
    }

    func stop() {
        lastError = nil
        guard let process, process.isRunning, !stopping else { return }
        stopping = true
        process.terminate()
    }

    deinit { stop() }
}
