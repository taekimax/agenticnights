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
        var failFirst = true
        let cover = DisplayBlackout(backend: .init(
            displays: { [("first", 1), ("second", 2)] },
            read: { _ in original },
            blacken: { blackened.append($0) },
            restore: { ramp, id in
                precondition(ramp.red == original.red)
                restored.append(id)
                return id == 1 && failFirst ? .failure : .success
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
    }
}
