# Candidate13: Candidate12 tray UX patch

Only the tray window interaction has changed. A single left-button release calls
`WindowManager.ShowOrActivate(vm)` through the application's Dispatcher. It lazily
creates MainWindow with the existing application VM, or shows/restores/activates
the existing window. A visible maximized window remains maximized.

The first release in a double-click already opens the window. The subsequent
`WM_LBUTTONDBLCLK` and its release do not activate it again. The next independent
click still works. Right-button release retains the existing context menu.
The tooltip now describes a single click.

The second-instance IPC SHOW handler is unchanged; `ShowMainWindow` delegates to
the same presentation-only operation. No RuntimeCoordinator, VPN, Zapret,
OpenVPN, process ownership, or settings/routing code changed.

Candidate13 is used because `Assert-ImmutableRelease.ps1` rejects overwriting
an existing artifact with different contents. Candidate12 and its review ZIP
remain intact. ProductVersion is still `1.0.0-beta.1`; FileVersion is `1.0.0.1`.

## Validation

Five new tests send the actual native tray callback messages to TrayIconService's
HWND and exercise real WPF windows and WindowManager:

- TraySingleLeftClickShowsWindow
- TraySingleLeftClickLazilyCreatesWindow
- TraySingleLeftClickDoesNotRequestReconcile
- TrayRightClickStillOpensContextMenu
- TrayDoubleClickDoesNotCauseDuplicateWindowActivation

The tests cover hidden/minimized restoration, visible/maximized focus, lazy
creation/reuse, no coordinator loop request, the real context menu, and the full
DOWN/UP/DBLCLK/UP message sequence followed by another independent click.
Application runtime monitors are disabled by the existing isolated test setup.

Final full suite: **469 executed, 469 passed, 0 failed, 0 skipped**. Build and
self-contained win-x64 publish completed without warnings. No source edits
followed the final test run. The new EXE was not started against the user's live
network; the running VPN was not stopped or reconfigured.

Artifact: `artifacts/NetCat-1.0.0-beta.1-Candidate13/NetCat.exe`.
Fresh TRX, logs, EXE hash/version and patch source hashes:
`artifacts/Candidate13-verification/`.

**Not published.**
