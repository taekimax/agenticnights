# Agentic Nights for Windows 0.3

Native per-user WinForms companion. On mains power it requests idle-sleep
prevention. Windows keeps control over lock, authentication, lid, forced sleep,
and battery operation. This does not hide confidential information or bypass a
Windows lock. Do not use display dimming as a replacement for Win+L.

The built-in panel dims after 15 idle minutes by default, matching the current
Jessie Mac configuration. The tray offers delay presets, an auto-dim switch,
restore, Windows lock, and exit. Left-click dims; right-click opens the menu.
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
