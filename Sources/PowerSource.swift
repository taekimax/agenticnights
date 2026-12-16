import Foundation
import IOKit.ps
import CoreGraphics
import ColorSync

final class PowerSource {
    private var source: CFRunLoopSource?
    private var recovery: Timer?
    var onChange: (() -> Void)?

    func start() {
        guard source == nil else { return }
        source = IOPSNotificationCreateRunLoopSource({ context in
            guard let context else { return }
            Unmanaged<PowerSource>.fromOpaque(context).takeUnretainedValue().onChange?()
        }, Unmanaged.passUnretained(self).toOpaque())?.takeRetainedValue()
        if let source { CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes) }
    }

    func sample() -> Supply {
        let result = Self.read()
        if result == .unknown || source == nil {
            // Recover even if a missing notification source never signals a change.
            if recovery == nil {
                let timer = Timer(timeInterval: 30, repeats: false) { [weak self] _ in
                    self?.recovery = nil
                    self?.start()
                    self?.onChange?()
                }
                recovery = timer
                RunLoop.main.add(timer, forMode: .common)
            }
        } else {
            recovery?.invalidate()
            recovery = nil
        }
        return result
    }

    static func read() -> Supply {
        guard let snapshot = IOPSCopyPowerSourcesInfo()?.takeRetainedValue(),
              let provider = IOPSGetProvidingPowerSourceType(snapshot)?.takeUnretainedValue() else { return .unknown }
        if provider as String == kIOPSACPowerValue { return .ac }
        guard provider as String == kIOPSBatteryPowerValue,
              let sources = IOPSCopyPowerSourcesList(snapshot)?.takeRetainedValue() as? [CFTypeRef] else { return .unknown }
        var reading: Supply?
        for item in sources {
            guard let info = IOPSGetPowerSourceDescription(snapshot, item)?.takeUnretainedValue() as? [String: Any],
                  info[kIOPSTypeKey] as? String == kIOPSInternalBatteryType,
                  info[kIOPSIsPresentKey] as? Bool != false else { continue }
            guard reading == nil, info[kIOPSPowerSourceStateKey] as? String == kIOPSBatteryPowerValue else { return .unknown }
            reading = .battery(current: (info[kIOPSCurrentCapacityKey] as? NSNumber)?.doubleValue,
                               maximum: (info[kIOPSMaxCapacityKey] as? NSNumber)?.doubleValue)
        }
        return reading ?? .unknown
    }

    /// Include hardware mirror followers. An unidentified output cannot opt the Mac into display sleep.
    static func externalOnly() -> Bool {
        var count: UInt32 = 0
        guard CGGetOnlineDisplayList(0, nil, &count) == .success, count > 0 else { return false }
        var ids = [CGDirectDisplayID](repeating: 0, count: Int(count) + 1)
        guard CGGetOnlineDisplayList(UInt32(ids.count), &ids, &count) == .success,
              count > 0, count < ids.count else { return false }
        return ids.prefix(Int(count)).allSatisfy {
            CGDisplayIsOnline($0) != 0 && CGDisplayIsBuiltin($0) == 0 &&
            CGDisplayVendorNumber($0) != 0 && CGDisplayModelNumber($0) != 0 &&
            CGDisplayCreateUUIDFromDisplayID($0) != nil
        }
    }

    deinit {
        if let source { CFRunLoopSourceInvalidate(source) }
        recovery?.invalidate()
    }
}
