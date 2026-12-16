import AppKit
@preconcurrency import Sparkle

final class AppUpdater: NSObject, SPUUpdaterDelegate {
    var canBeginUpdate: () -> Bool = { true }
    var onChange: (() -> Void)?
    private var controller: SPUStandardUpdaterController!
    private let history = UpdateHistory(defaults: .standard, build: Bundle.main.infoDictionary?["CFBundleVersion"] as? String ?? "")
    private var timer: Timer?
    private var failed = false
    private var receivedResult = false
    private(set) var checking = false
    private(set) var blocksBlackout = false

    var canCheck: Bool { !checking && !blocksBlackout && controller?.updater.canCheckForUpdates == true }
    var availableVersion: String? { history.availableVersion }
    var lastSuccess: Date? { history.lastSuccess }
    var canInstall: Bool { availableVersion != nil && canCheck && canBeginUpdate() }
    var automaticallyChecks: Bool {
        get { history.automaticallyChecks }
        set { history.automaticallyChecks = newValue; schedule() }
    }

    var statusText: String {
        if checking { return tr("update.checking") }
        if failed { return tr("update.failed") }
        if let availableVersion { return tr("update.available", ["version": availableVersion]) }
        return tr(lastSuccess == nil ? "update.never" : "update.current")
    }

    var details: String {
        let installed = Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "–"
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: Localization.shared.language)
        formatter.dateStyle = .medium
        formatter.timeStyle = .short
        let last = lastSuccess.map { formatter.string(from: $0) } ?? "–"
        return tr("update.installed", ["version": installed]) + " · " + statusText + "\n" +
            tr("update.last", ["date": last])
    }

    func start() {
        controller = SPUStandardUpdaterController(startingUpdater: false, updaterDelegate: self, userDriverDelegate: nil)
        controller.startUpdater()
        schedule()
        onChange?()
    }

    private func schedule() {
        timer?.invalidate()
        timer = nil
        guard !checking, !blocksBlackout, let delay = history.delay(failed: failed) else { return }
        timer = Timer.scheduledTimer(withTimeInterval: max(1, delay), repeats: false) { [weak self] _ in
            guard let self, self.automaticallyChecks else { return }
            self.check()
        }
    }

    func check() {
        guard canCheck, !controller.updater.sessionInProgress else { return }
        timer?.invalidate()
        checking = true
        receivedResult = false
        onChange?()
        // Silent even during a blackout. Only review() can open Sparkle's UI.
        controller.updater.checkForUpdateInformation()
    }

    func review() {
        guard canInstall else { return }
        timer?.invalidate()
        blocksBlackout = true
        receivedResult = false
        onChange?()
        controller.checkForUpdates(nil)
    }

    func updater(_ updater: SPUUpdater, mayPerform updateCheck: SPUUpdateCheck) throws {
        if updateCheck == .updateInformation && checking { return }
        guard updateCheck == .updates, blocksBlackout, canBeginUpdate() else {
            throw NSError(domain: "com.tk.agenticnights.Updater", code: 1,
                          userInfo: [NSLocalizedDescriptionKey: tr("update.endBlackout")])
        }
    }

    func updater(_ updater: SPUUpdater, didFindValidUpdate item: SUAppcastItem) {
        history.record(available: item.displayVersionString)
        receivedResult = true
    }

    func updaterDidNotFindUpdate(_ updater: SPUUpdater) {
        history.record(available: nil)
        receivedResult = true
    }

    func updater(_ updater: SPUUpdater, didFinishUpdateCycleFor updateCheck: SPUUpdateCheck, error: Error?) {
        if updateCheck == .updatesInBackground { return }
        failed = !receivedResult && error != nil
        checking = false
        blocksBlackout = false
        schedule()
        DispatchQueue.main.async { [weak self] in self?.onChange?() }
    }
}
