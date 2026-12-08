# Agentic Nights for Windows 0.4

Native per-user WinForms companion. On mains power it requests idle-sleep
prevention. Windows keeps control over lock, authentication, lid, forced sleep,
and battery operation. This does not hide confidential information or bypass a
Windows lock. Do not use display dimming as a replacement for Win+L.

The built-in panel dims after 15 idle minutes by default, matching the current
Jessie Mac configuration. The tray offers delay presets, an auto-dim switch,
restore, Windows lock, and exit. Left-click or Ctrl+Alt+Win+B dims; when already
dimmed the same action requests Windows lock. Right-click opens the menu.

For normal restoration, the app waits for the genuine Windows session-lock
notification before raising brightness, so the native sign-in screen can be
seen; unlock via Windows Hello fingerprint or the existing Windows fallback.
Automatic dimming is paused while the session is locked and restarts its delay
after unlock. If the lock request is refused, use Win+L. The app does not
enroll, capture, store or verify credentials.
The user can also raise brightness with the normal Windows brightness control.
The original level is recorded before dimming; on restore, a changed level chosen
by the user is left intact. There is no gamma modification or password storage.
The Windows tray and executable reuse the existing macOS moon brand artwork,
resized to 16, 32, 48 and 64 pixels in the icon resource.

Build on x64 Windows with built-in .NET Framework tools from this folder
(PowerShell):

    $csc = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $csc /nologo /warnaserror+ /target:winexe /platform:x64 /out:AgenticNights.exe /win32icon:AgenticNights.ico /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll AgenticNights.cs

Run the executable in the interactive session. A shortcut in the current user's
Startup folder makes it start after sign-in. Windows 11 may hide a new tray icon:
enable **Agentic Nights for Windows** under **Personalization > Taskbar > Other
system tray icons**. No administrator privilege is needed for the app itself.

Self-tests: pass `--self-test` to check power request acquire/release;
`--icon-test` to verify the embedded icon loads; `--dim-test` to test a temporary
minimum-to-original brightness round trip. Only run the brightness test on a
supported active internal panel when a transient adjustment is safe.

Verified on Windows 11: native power request acquire/release, icon extraction, and panel minimum/original brightness round trip.

Recovery: the current-user Startup shortcut has been tested by launching it
after the process was stopped. Windows sign-in is still required after a cold
start or update reboot; the app does not provide unattended pre-login access.
A real fingerprint and reboot were not exercised in the remote installation.
