import CoreGraphics

@main
struct BlackoutRecoveryTests {
    static func main() throws {
        var firstStart = BlackoutStartupGate(currentBuild: "B1", acknowledgedBuild: nil)
        precondition(firstStart.isPaused)
        firstStart.acknowledge()
        precondition(!firstStart.isPaused)
        precondition(!BlackoutStartupGate(currentBuild: "B1", acknowledgedBuild: "B1").isPaused)
        precondition(BlackoutStartupGate(currentBuild: "B2", acknowledgedBuild: "B1").isPaused)
        precondition(BlackoutStartupGate(currentBuild: nil, acknowledgedBuild: nil).isPaused)
        print("PASS: unacknowledged, changed and unknown macOS builds pause automatic blackout")

        let original = DisplayBlackout.Ramp(red: [0.5], green: [0.5], blue: [0.5])
        var blackened: [UInt32] = []
        var restored: [UInt32] = []
        let black = DisplayBlackout.Ramp(red: [0], green: [0], blue: [0])
        var ramps: [UInt32: DisplayBlackout.Ramp] = [1: original, 2: original]
        var displays: [(String, UInt32)] = [("first", 1), ("second", 2)]
        var failFirst = true
        let cover = DisplayBlackout(backend: .init(
            displays: { displays },
            read: { ramps[$0]! },
            blacken: { blackened.append($0); ramps[$0] = black },
            restore: { ramp, id in
                precondition(ramp.red == original.red)
                restored.append(id)
                if id == 1 && failFirst { return .failure }
                ramps[id] = ramp
                return .success
            }
        ))
        try cover.begin()
        precondition(blackened == [1, 2])
        precondition(cover.end().count == 1 && !cover.isActive)
        precondition(restored == [1, 2])
        try cover.refresh()
        precondition(blackened == [1, 2])
        failFirst = false
        precondition(cover.end().isEmpty && restored == [1, 2, 1])
        print("PASS: restore all displays independently and retry only failed originals")
        // Authentication needs its gamma back temporarily, not a teardown.
        // A cancellation must re-blacken without treating the temporary ramp
        // as a new original; a failed restore must also retain that original.
        blackened.removeAll()
        restored.removeAll()
        try cover.begin()
        try cover.illuminateAuthentication()
        precondition(cover.isActive && restored == [1, 2])
        try cover.refresh()
        precondition(blackened == [1, 2, 1, 2])
        failFirst = true
        do {
            try cover.illuminateAuthentication()
            preconditionFailure("expected the restore error")
        } catch is DisplayBlackout.Failure {}
        try cover.refresh()
        failFirst = false
        precondition(cover.end().isEmpty && restored == [1, 2, 1, 1, 2])
        print("PASS: prompt illumination retains originals across cancellation and a restore error")

        restored.removeAll()
        try cover.begin()
        try cover.illuminateAuthentication()
        precondition(cover.end().isEmpty && cover.end().isEmpty && restored == [1, 2])
        try cover.begin()
        displays = []
        precondition(cover.end().isEmpty && cover.needsRestore)
        displays = [("first", 3), ("replacement", 1), ("second", 2)]
        ramps[3] = black
        let edited = DisplayBlackout.Ramp(red: [0.8], green: [0.8], blue: [0.8])
        ramps[1] = edited
        ramps[2] = edited
        precondition(cover.end().isEmpty && !cover.needsRestore)
        precondition(restored == [1, 2, 3] && ramps[1] == edited && ramps[2] == edited)
        print("PASS: no duplicate prompt restore, temporary disconnect, UUID remap and newer gamma wins")

        var writes = 0
        var current = original
        let partial = DisplayBlackout(backend: .init(displays: { [("a", 1)] },
            read: { _ in current }, blacken: { _ in current = black },
            restore: { ramp, _ in writes += 1; current = ramp; return .failure }))
        try partial.begin()
        precondition(partial.end().count == 1 && partial.needsRestore)
        precondition(partial.end().isEmpty && writes == 1 && !partial.needsRestore)
        print("PASS: failed write with successful readback is never replayed")
    }
}
