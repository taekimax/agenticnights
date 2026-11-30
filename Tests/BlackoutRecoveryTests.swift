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
    }
}
