# Agentic Nights for Windows 0.10

Keep a Windows desktop available for agents while the local screens are black.
This per-user WinForms app runs after sign-in. It never signs in to Windows.

## Tray controls

- **Now** lets you black out, app-lock or restore all active displays. Left-click
  the tray icon or press Ctrl+Alt+Win+B to toggle ordinary blackout. A local
  key, mouse or touchpad event can restore the desktop. Remote and injected
  input are filtered on a best-effort basis.
- **AC or battery 20%+** controls idle sleep prevention, display power, the idle
  action and its delay. The default delay is 15 minutes and the minimum is five.
  App lock takes priority over ordinary blackout on idle.
- **App** lets you set or reset a separate 4–12 digit code while unlocked.
  A fresh process starts unlocked and retains your preferences.

App lock is a convenience feature. Its covers allow input to pass through while
black, so an agent can keep working. A local event brings up the code prompt.
Use the Windows lock for security. When Windows locks, the app restores the
screen and steps aside for normal sign-in. A restart also clears the app lock.

## Display and power behavior

The app covers each active desktop output and asks Windows to exclude the
covers from compatible capture APIs. Test the actual capture tool before relying
on it. External monitors show black and retain their hardware brightness. The
app also lowers a supported internal panel to its minimum. It saves the previous
level before writing, checks the panel identity and retries incomplete restores.
A later manual brightness setting takes precedence.

Keep PC awake requests system and display availability. Windows display sleep
is an option only when every active connector is identified as external. An
internal or unrecognized display keeps the display request enabled while the
local session is open. The Windows power plan controls idle timeouts.

Below 20% on battery, the app releases both requests and pauses new blackouts.
If app lock is active it requests a native Windows lock and waits for
confirmation. Otherwise Windows can sleep normally. On wake the app restores
the display, clears its own lock and starts a fresh idle interval. Windows
controls native sign-in, lid actions, updates, sleep and battery protections.
The app does not change those policies.

## Build and check

Run the following in PowerShell from the windows directory on x64 Windows
with .NET Framework 4.8 and an interactive desktop.

    .\Build.ps1 -Test

The executable and hidden UI previews are in `.build`. The test modes exercise
simulated power, session, monitor and brightness transitions plus hidden
WinForms controls. They do not lock Windows, change brightness or suspend
the PC. For a separate read-only hardware check, run
`.\.build\AgenticNights.exe --probe | Out-String`.

To run the app, launch `.\.build\AgenticNights.exe` without arguments.
Exit a previous instance first. For automatic startup, place a shortcut to
your installed executable in the current user's Startup folder. Preferences
and recovery state live under `%LOCALAPPDATA%\AgenticNights`.

Verify physical blackout, agent visibility and input, local restore, native
sign-in, docking and battery sleep on an attended machine.
