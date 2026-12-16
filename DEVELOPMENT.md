# Development

Both platforms share `main`. Mac sources, tests and scripts remain at the root. [Windows build and test instructions](windows/README.md#build-and-check) and the complete Windows implementation live under `windows/`. Use separate versions and tags for each platform.

**Release routing.** Keep the existing Mac `v<version>` tags. Sparkle reads `updates/macos/appcast.xml` from the raw main branch. Older clients still read `releases/latest/download/appcast.xml` from this repository. The [Windows channel](windows/README.md#publishing-a-windows-update) uses `updates/windows/stable.txt` on main. Use `windows-v<version>` tags for Windows and leave Windows-only releases unmarked as latest (for example, `gh release create windows-v<version> --latest=false` with the appropriate assets and target). After publishing, verify that the latest release still serves the signed Mac appcast and its referenced archive.

## macOS

Swift / AppKit, macOS 13+, Sparkle 2.10.1. Version 2.4.0 (build 22). [User guide](README.md).

## Build and delivery

| Command | Purpose |
| --- | --- |
| `./Scripts/build.sh` | Build and ad-hoc sign `.build/agenticnights.app`; two compiler threads |
| `./Scripts/install.sh` | Quit the installed app, retain it in Trash, install and compare payloads |
| `open /Applications/agenticnights.app` | Launch the installed app |
| `./Scripts/test.sh` | Schedule/settings migration, localization, simulated brightness, click classification, gamma recovery, supply, session policy and update history checks |
| `./Scripts/test-interactions.sh` | Carbon shortcut registration and offscreen English/Korean Settings behavior/layout checks |
| `./Scripts/test-updates.py` | Opt-in real Sparkle cancel, tamper rejection, install and relaunch in isolated scratch apps; release key in Keychain required |
| `./Scripts/prepare-release.sh release-notes.html` | Build, ZIP, generate appcast and verify the archive signature without publishing |
| `./Scripts/test-privacy-live.sh [output-directory]` | Opt-in real gamma lifecycle checks |
| `./Scripts/test-privacy-live.sh [output-directory] --authentication` | Open real macOS authentication; requires a human to authenticate or cancel |

Keep generated output in `.build/`. Preserve settings, translations and useful evidence. Use SSH for authenticated Git operations. The installed app root must remain owner-writable; do not change payload permissions recursively. Build, signing, installation, launch and live behavior require separate evidence. See the [current delivery record](docs/no-permission-delivery-2026-11-02.md) for PASS, FAIL and NOT RUN results; commands listed here are instructions, not a claim they were run.

The build packages `Resources/Brand/agenticnights-moon-transparent-v1.png` into `AppIcon.icns` with `Scripts/build-icon.sh`. Source artwork and generation/cleanup records remain in `Resources/Brand/`.

## Ownership

All files below are under `Sources/`.

| File | Responsibility |
| --- | --- |
| `DisplayBlackout.swift` | Save full gamma ramps, blacken connected displays, restore originals |
| `BlackoutStartupGate.swift` | Automatic blackout gate for first or changed macOS builds |
| `DisplayBrightness.swift` | Historical DisplayServices helper; not used by the app blackout |
| `PhysicalClickMonitor.swift` | Global and local AppKit mouse-down monitors; source-state 1 classification; pass events through |
| `PrivacyLockController.swift` | Blackout lifecycle, visible authentication recovery, VoiceOver observation and macOS lock request |
| `UserActivity.swift` | Physical-input idle duration, capped after wake/session return |
| `Schedule.swift` | Settings decoding/migration, inactivity deadline and independent sleep-prevention deadline |
| `PowerSource.swift` and `PowerPolicy.swift` | IOKit supply monitoring, online display classification, assertion and low-battery handoff decisions |
| `SessionPolicy.swift` | Workspace events, console observation, native lock request and wake deduplication |
| `SleepPrevention.swift` | Own `caffeinate -di` or `-i`, bounded by parent PID and optional remaining duration |
| `Shortcut.swift` | Shortcut representation, validation and display |
| `GlobalShortcut.swift` | Carbon shortcut registration and replacement |
| `SettingsWindow.swift` | Four-section settings window; immediate valid edits and minute-field validation |
| `LaunchAtLogin.swift` | `SMAppService.mainApp` login-item registration; macOS owns the state |
| `AppUpdater.swift` | Sparkle information probes and explicit interactive review |
| `main.swift` | Menu, icon actions, system notifications, one-shot deadlines, settings persistence and changed-state status output |
| `LegacyPasswordCleanup.swift` | One-time removal of the retired credential through the system utility |
| `Localization.swift` | Bundled English/Korean, language selection, validated user overrides and old-default recognition |

## Behavior

Gamma is the normal blackout mechanism. Global and local mouse monitors run only during active blackout and observe left/right/other button presses. Both monitors are intentional: global monitoring covers other apps, while local monitoring covers this app. Events pass through unchanged. Hardware source-state 1 requests dismissal; normal session/private-source automation does not. Movement, scrolling and keyboard events are not monitored for dismissal. The first click and all keyboard input reach the front app.

Automatic blackout uses HID idle time and a one-shot timer for the remaining quiet interval. Input before the deadline causes recalculation when it fires. Wake, session return, settings changes and menu closure recalculate the wait. Settings and open menus suppress automatic blackout. No one-second polling loop remains. Display configuration changes reapply gamma immediately, then after 5 and 10 seconds; pending callbacks are cancelled during suspension or authentication.

`LocalAuthentication` uses `.deviceOwnerAuthentication`. Normal protected dismissal orders black, non-key, mouse-transparent backdrops at floating-window level before temporarily restoring the gamma ramps. It does not activate the app or use the former screen-saver window level. Success removes the backdrops and ends blackout; cancellation re-blacks before removing them. Display layout changes cancel an in-flight prompt. Sleep, session switching and macOS Lock Screen remove the app's backdrops so the system retains control. Graphics recovery retains a separate usable-output path. Automatic blackout still requires acknowledgement on a first or changed macOS build; sleep prevention is unaffected.

While blackout is active, enabling VoiceOver requests `SACLockScreenImmediate`. Display sleep or session resignation ends ordinary blackout and suspends protected blackout. A protected return without handoff uses a non-key backdrop until local authentication. System wake and confirmed native lock clear both modes. A distributed lock notification yields output immediately. The private CGSSessionScreenIsLocked flag on the current console provides best-effort corroboration. A lock request alone never authenticates. The full idle delay starts on an available session. Saved automatic delays clamp to 5–1440 minutes while prevention retains 1–1440 minutes. Ordinary Quit, Cmd-Q and SIGTERM require authentication when protected blackout is active; system shutdown/logout may proceed. Force termination remains outside this lifecycle.

Below 20% on battery and with unknown supply, both assertions are released. Already active protection on the transition to low power requests native lock, with transient retries spaced 30 seconds apart. Manual and automatic blackout remain available. Only confirmed external-only layouts can opt into display sleep while prevention is active. Inactive or locked sessions drop the display request, and system sleep releases both.

Sleep prevention is independent of blackout and authentication. It owns one `caffeinate` process: `-di` with Keep Display On, otherwise `-i`, plus `-w <app-pid>` and optional `-t <remaining-seconds>`. Duration changes restart the deadline; input and relaunch do not. A display-option change preserves the deadline. Expiry disables prevention and returns control to macOS. No daily hours or persistent power-setting changes are used.

Open at login registers the app bundle with `SMAppService.mainApp`. The state is read from macOS each time Settings refreshes or becomes key, so approval or removal in System Settings › Login Items is reflected; it is not stored in `VeilSettings`. `status.json` records it as `launchAtLogin` (`enabled`, `disabled`, `requiresApproval`, `unavailable`).

Settings apply immediately. Minute fields commit on Return or focus departure; invalid values preserve the previous setting. A failed shortcut registration preserves the prior shortcut. Turning Require Authentication off needs a separate `.deviceOwnerAuthentication` prompt; the checkbox keeps its value until that prompt succeeds. An account without a login password can turn it off directly. Every other setting, including sleep controls, changes without authentication. Enabling the option is refused when macOS cannot authenticate the account.

## Data and migration

- Settings: JSON under `settings` in UserDefaults domain `com.tk.agenticnights`.
- Translations: `~/Library/Application Support/agenticnights/Translations/`.
- Status: `~/Library/Application Support/agenticnights/status.json`; check `running`, PID and `bundlePath` before relying on it.

Old `passwordProtection` becomes `requireAuthentication`. `LegacyPasswordCleanup` removes the retired `com.tk.agenticnights.unlock` / `privacy-cover-password` entry through `/usr/bin/security`; `legacyPasswordRemoved` is recorded only after removal or confirmation that the item is absent. The app stores no new authentication secret. Old sleep settings default Keep Display On to true. Icon values `both`/`cover` become `blackOut`, and `awake` becomes `toggleSleep`. Obsolete schedules and movement-dismissal fields are discarded on encoding.

English defines translation keys and tokens. Both active catalogs contain the plan wording plus existing Edit-menu and shortcut-editor strings. Invalid overrides fall back to the selected bundled language, then English. `legacy-v1.2.json` through `legacy-v1.5.json` recognize previously exported defaults without rewriting user files. Historical catalogs intentionally retain retired wording as migration data; they are not exported as selectable languages.

Status records blackout/authentication state, settings, localization warnings and the owned caffeinate PID. It does not record credentials, keystrokes or screenshots. Identical status payloads are not rewritten.

## References and verification

[Curtain](https://github.com/acamarata/curtain/tree/0b2295fc15f5a0e3f2ad8ffd36684f8d7c4809a8) informs gamma blackout, event-source classification, temporary non-key backdrops and macOS lock requests. [RustDesk](https://github.com/rustdesk/rustdesk/blob/3b7e2cebd9303a43eecb9bc96921548df846f45d/src/platform/macos.mm) informs display-reconfiguration-triggered gamma refresh. Original gamma ramps are preserved. No RustDesk code is incorporated.

[KeepingYouAwake](https://github.com/newmarcel/KeepingYouAwake/blob/2be93dd7f390b23fbca934ff3b1ac03468a80077/Packages/KYASleepWakeTimer/Sources/KYASleepWakeTimer/KYASleepWakeTimer.m) informs the parent-bounded caffeinate process and finite-duration timeout.

The [2.0 delivery record](docs/no-permission-delivery-2026-11-02.md) owns current evidence and pending checks. Pure click classification and injected brightness tests cannot establish physical click delivery, panel appearance or brightness restoration on hardware. The opt-in live harness reads real gamma ramps and can request system authentication; it does not establish every human scenario. Touch ID and password separately, cancellation/Cmd-Tab, VoiceOver lock, protected quit paths, monitor hot-plug, physical gamma restoration, agent capture/input compatibility, both UI languages and power comparisons require individually recorded results. DisplayLink is unsupported. `Experiments/PrivacyProbe` remains historical evidence rather than a current product path.

Distribute [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) with the app.

## Sparkle releases

`Scripts/fetch-sparkle.sh` pins the official 2.10.1 archive and SHA-256; the framework, its original signed helpers, symlinks and license are embedded without re-signing upstream code. The host retains its existing ad-hoc signature. Current output targets the build Mac’s architecture (arm64 here), macOS 13+. This is not a Developer ID signed or notarized distribution.

The EdDSA private key is in this Mac’s login Keychain under Sparkle’s `com.tk.agenticnights` account. Only the public key is in `Resources/Info.plist`. To set up signing on another Mac, transfer the key using Sparkle’s `generate_keys -x` / `-f` workflow through a secure private location; never commit or upload the exported key. Keep a secure backup before erasing the keychain. The preparation script refuses a mismatched key.

For each release:

1. Increment both version strings in `Resources/Info.plist`; update the guides and write release notes as an HTML fragment.
2. Run the relevant tests and `./Scripts/prepare-release.sh /absolute/path/release-notes.html`. Output is `.build/releases/v<version>/`; repeated preparation of the same version is refused to preserve the reviewed archive.
3. Review the appcast, including version, architecture, asset URL and signature. Commit and push the source to `git@github.com:taekimax/agenticnights.git`.
4. Create a draft GitHub Release tagged `v<version>` at that exact commit. Upload `agenticnights-<version>-<arch>.zip` and `appcast.xml` from the prepared directory, then publish it as the latest release. Do not publish a latest release without its appcast.
5. Fetch `https://github.com/taekimax/agenticnights/releases/latest/download/appcast.xml` and the referenced ZIP; compare their bytes with the prepared files. Install the same staged app and verify signature/payload equality with `./Scripts/install.sh`, then launch separately.
6. Once the assets are verified, copy the generated appcast to `updates/macos/appcast.xml`, commit it on main and verify the raw feed. Source pushes alone must never advertise unpublished builds.

The app migrates the previous explicit check preference once, defaulting to on. `SUEnableAutomaticChecks=false` disables Sparkle’s scheduled UI. The app schedules information-only probes daily with an hourly retry on failure. Failed probes retain the last successful result. A build change clears stale results. Only explicit review starts interactive Sparkle, which requires a visible, available session and pauses blackout. `SUAllowsAutomaticUpdates=false` and `SUVerifyUpdateBeforeExtraction=true` keep download approval and archive verification in Sparkle. A user-approved update may install on quit after deferring restart.

Official references: [setup](https://sparkle-project.org/documentation/), [publishing](https://sparkle-project.org/documentation/publishing/), [updater API](https://sparkle-project.org/documentation/api-reference/Protocols/SPUUpdaterDelegate.html).
