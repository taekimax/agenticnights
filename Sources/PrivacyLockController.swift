import AppKit
import LocalAuthentication
import QuartzCore

/// Hides physical display output while keeping the desktop available to agents.
/// All lifecycle methods and callbacks run on the main thread.
final class PrivacyLockController {
    private let blackout = DisplayBlackout()
    private let input = PhysicalClickMonitor()
    private var backdrops: [AuthenticationBackdrop] = []
    private var context: LAContext?
    private var authenticationGeneration = 0
    private var voiceOverObservation: NSKeyValueObservation?
    private var refreshWork: [DispatchWorkItem] = []
    private var refreshGeneration = 0
    private var suspended = false
    private var authenticationRequired = false
    private var reportedFailure = false
    private var restoreRetry: DispatchWorkItem?
    private(set) var isCovered = false
    private(set) var isAuthenticating = false
    private(set) var isYielding = false
    var isDisplayCovered: Bool { isCovered && !suspended && !isYielding }
    var hasAuthenticationBackdrop: Bool { !backdrops.isEmpty }
    var isLocked: Bool { isCovered && authenticationRequired }
    var onPhysicalClick: ((NSEvent) -> Void)?
    var onChange: (() -> Void)?
    var onError: ((String) -> Void)?
    var onUnlock: (() -> Void)?
    var onAuthenticationCancelled: (() -> Void)?

    func start(requireAuthentication: Bool) throws {
        guard !isCovered else { requestUnlock(); return }
        restoreRetry?.cancel(); restoreRetry = nil
        input.onClick = { [weak self] event in
            self?.onPhysicalClick?(event)
            self?.requestUnlock()
        }
        try input.start()
        do { try blackout.begin() }
        catch { input.stop(); throw error }
        authenticationRequired = requireAuthentication
        isCovered = true
        suspended = false
        reportedFailure = false
        observeVoiceOver()
        onChange?()
    }

    func requestUnlock(retry: Bool = false) {
        guard isCovered, !suspended else { return }
        if isAuthenticating {
            guard retry else { return }
            _ = invalidateAuthentication()
        }
        guard authenticationRequired else { shutdown(); onUnlock?(); return }
        let authentication = LAContext()
        var error: NSError?
        guard authentication.canEvaluatePolicy(.deviceOwnerAuthentication, error: &error) else {
            authentication.invalidate()
            let message = (error ?? LAError(.passcodeNotSet) as NSError).localizedDescription
            if Self.isPasscodeNotSet(error) {
                shutdown()
                onUnlock?()
            } else {
                cancelAuthentication()
            }
            onError?(message)
            return
        }
        authenticationGeneration += 1
        let generation = authenticationGeneration
        context = authentication
        isAuthenticating = true
        if !isYielding && backdrops.isEmpty {
            do {
                try showAuthenticationBackdrops()
                try blackout.illuminateAuthentication()
            } catch {
                cancelAuthentication()
                onError?(error.localizedDescription)
                return
            }
        }
        // Do not take focus. The backdrop sits below system dialogs and does
        // not participate in input; LocalAuthentication owns its own UI.
        onChange?()
        authentication.evaluatePolicy(.deviceOwnerAuthentication,
                                      localizedReason: tr("blackout.authReason")) { [weak self] success, _ in
            DispatchQueue.main.async {
                guard let self, self.isAuthenticating,
                      self.authenticationGeneration == generation else { return }
                if success {
                    self.shutdown()
                    self.onUnlock?()
                } else {
                    self.cancelAuthentication()
                }
            }
        }
    }

    /// Returns why macOS account authentication cannot run, or nil if it can.
    static func authenticationUnavailableReason() -> String? {
        let context = LAContext()
        defer { context.invalidate() }
        var error: NSError?
        guard !context.canEvaluatePolicy(.deviceOwnerAuthentication, error: &error) else { return nil }
        return (error ?? LAError(.passcodeNotSet) as NSError).localizedDescription
    }

    /// An account without a login password can never pass account authentication.
    static func isPasscodeNotSet(_ error: NSError?) -> Bool {
        error?.domain == LAErrorDomain && error?.code == LAError.Code.passcodeNotSet.rawValue
    }

    /// Cancel authentication before reconciling changed screens; the previous
    /// backdrops no longer describe the active display layout.
    func refreshScreens() {
        guard isCovered, !suspended else { return }
        if isYielding { restoreOutput(retry: false); return }
        if isAuthenticating { cancelAuthentication() }
        guard isDisplayCovered else { return }
        cancelRefreshes()
        refreshDisplays()
        guard isCovered, !suspended else { return }
        let generation = refreshGeneration
        for delay in [5.0, 10.0] {
            let work = DispatchWorkItem { [weak self] in
                guard let self, self.refreshGeneration == generation,
                      self.isDisplayCovered else { return }
                self.refreshDisplays()
            }
            refreshWork.append(work)
            DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: work)
        }
    }

    /// Keep blackout intent while macOS owns a sleeping, locked or inactive
    /// session; restore display output so the system's login UI remains usable.
    func suspend() {
        guard isCovered, !suspended else { return }
        suspended = true
        cancelRefreshes()
        let wasAuthenticating = invalidateAuthentication()
        stopObservingVoiceOver()
        input.stop()
        restoreOutput(retry: false)
        removeAuthenticationBackdrops()
        if wasAuthenticating { onAuthenticationCancelled?() }
        onChange?()
    }

    func resume() {
        guard isCovered, suspended else { return }
        suspended = false
        if isYielding {
            restoreOutput(retry: true)
            onChange?()
            return
        }
        restoreRetry?.cancel(); restoreRetry = nil
        do {
            try input.start()
            try blackout.begin()
            reportedFailure = false
            observeVoiceOver()
            refreshScreens()
        } catch {
            input.stop()
            handleFailure(error.localizedDescription)
        }
        onChange?()
    }

    /// Direct teardown is reserved for successful authentication, ordinary
    /// dismissal and system shutdown. Protected user requests use requestUnlock.
    func shutdown() {
        cancelRefreshes()
        _ = invalidateAuthentication()
        stopObservingVoiceOver()
        input.stop()
        isCovered = false
        suspended = false
        isYielding = false
        restoreOutput(retry: false)
        removeAuthenticationBackdrops()
        onChange?()
    }

    private func cancelAuthentication() {
        _ = invalidateAuthentication()
        if !backdrops.isEmpty && isDisplayCovered {
            do { try blackout.refresh() }
            catch { handleFailure(error.localizedDescription) }
        }
        removeAuthenticationBackdrops()
        onAuthenticationCancelled?()
        onChange?()
    }

    private func showAuthenticationBackdrops() throws {
        let screens = NSScreen.screens
        guard !screens.isEmpty else {
            throw DisplayBlackout.Failure(message: "No screen is available for authentication.")
        }
        cancelRefreshes()
        backdrops = screens.map { screen in
            let window = AuthenticationBackdrop(contentRect: screen.frame, styleMask: .borderless,
                                                 backing: .buffered, defer: false)
            window.level = .floating
            window.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenAuxiliary]
            window.backgroundColor = .black
            window.isOpaque = true
            window.hasShadow = false
            window.ignoresMouseEvents = true
            window.isReleasedWhenClosed = false
            window.orderFrontRegardless()
            window.displayIfNeeded()
            return window
        }
        CATransaction.flush()
    }

    private func removeAuthenticationBackdrops() {
        backdrops.forEach { $0.orderOut(nil); $0.close() }
        backdrops.removeAll()
    }

    private func restoreOutput(retry: Bool) {
        if retry { restoreRetry?.cancel(); restoreRetry = nil }
        let errors = blackout.end()
        guard !errors.isEmpty else { return }
        onError?(errors.joined(separator: "\n"))
        if retry {
            let work = DispatchWorkItem { [weak self] in
                guard let self, !self.isDisplayCovered else { return }
                self.restoreOutput(retry: false)
            }
            restoreRetry = work
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5, execute: work)
        }
    }

    @discardableResult
    private func invalidateAuthentication() -> Bool {
        let wasAuthenticating = isAuthenticating
        authenticationGeneration += 1
        isAuthenticating = false
        context?.invalidate()
        context = nil
        return wasAuthenticating
    }

    private func observeVoiceOver() {
        stopObservingVoiceOver()
        voiceOverObservation = NSWorkspace.shared.observe(\.isVoiceOverEnabled, options: [.new]) { [weak self] _, _ in
            if Thread.isMainThread { self?.voiceOverChanged() }
            else { DispatchQueue.main.async { self?.voiceOverChanged() } }
        }
        voiceOverChanged()
    }

    private func stopObservingVoiceOver() {
        voiceOverObservation?.invalidate()
        voiceOverObservation = nil
    }

    private func voiceOverChanged() {
        guard isDisplayCovered, NSWorkspace.shared.isVoiceOverEnabled else { return }
        if Self.lockMac() { suspend() }
        else { onError?(tr("error.lock")) }
    }

    private func refreshDisplays() {
        guard isDisplayCovered, !isAuthenticating else { return }
        do { try blackout.refresh() }
        catch { handleFailure(error.localizedDescription) }
    }

    private func cancelRefreshes() {
        refreshGeneration += 1
        refreshWork.forEach { $0.cancel() }
        refreshWork.removeAll()
    }

    private func handleFailure(_ message: String) {
        if !authenticationRequired {
            shutdown()
            onUnlock?()
            onError?(message)
            return
        }
        guard !reportedFailure else { return }
        reportedFailure = true
        isYielding = true
        cancelRefreshes()
        stopObservingVoiceOver()
        input.stop()
        restoreOutput(retry: true)
        onError?(message)
        onChange?()
    }

    private static func lockMac() -> Bool {
        let path = "/System/Library/PrivateFrameworks/login.framework/Versions/Current/login"
        guard let library = dlopen(path, RTLD_LAZY) else { return false }
        defer { dlclose(library) }
        guard let symbol = dlsym(library, "SACLockScreenImmediate") else { return false }
        let lock = unsafeBitCast(symbol, to: (@convention(c) () -> Int32).self)
        return lock() == 0
    }

    deinit {
        refreshWork.forEach { $0.cancel() }
        restoreRetry?.cancel()
        context?.invalidate()
        voiceOverObservation?.invalidate()
        input.stop()
        blackout.end()
        backdrops.forEach { $0.close() }
    }
}

private final class AuthenticationBackdrop: NSWindow {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}
