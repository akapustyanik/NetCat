# Candidate32 UI control matrix

The main window inventories 101 interactive controls: 58 buttons, 6 toggles, 8
check boxes, 9 combo boxes, 12 text boxes, 7 tabs and one expander. This is
source-controlled evidence; it is not a claim that static XAML inspection is
runtime acceptance.

| Page | Control class | Test level | Result | Remaining requirement |
|---|---|---|---|---|
| Connection | VPN/TUN/Zapret/OpenVPN/Telegram controls, profiles | runtime/destructive | VM required | isolated Windows VM network acceptance |
| Profiles | import/edit/delete/test/select dialogs | local/runtime | VM required | fixture profile and dialog automation |
| Routing | rule editor, presets, Apply, explain/preview | destructive | VM required | route-safe isolated acceptance |
| Zapret | start/stop/test/cancel/strategy controls | runtime | Candidate32 recovery tests | WPF cancel-click and VM module smoke |
| Modules | check, prepare/install/rollback, Telegram WS | runtime | updater regressions | WPF fixture and VM update smoke |
| Settings | theme, persistence, autostart | local/runtime | VM required | relaunch/persistence acceptance |
| Journal | five actions | real WPF click (test double where system effect is unsafe) | scoped PASS | elevated Explorer handoff must be verified in VM |

## Journal controls

| Automation id | Action | WPF evidence | Terminal status |
|---|---|---|---|
| `journal-check-dns` | physical DNS capture | `JournalDnsButtonClickProducesObservableCompletion` | `result=ok` |
| `journal-retry-network` | bounded recovery request | `JournalRetryAndStopClicksHaveExactlyOneTerminalResult` | exactly one result |
| `journal-stop-all` | stop owned components | `JournalRetryAndStopClicksHaveExactlyOneTerminalResult` | exactly one result |
| `journal-open-log` | restricted shell-open owned diagnostic file | `JournalOpenButtonsClickUseRestrictedUnelevatedShell` | `ok method=unelevated-shell` |
| `journal-open-folder` | restricted shell-open owned log directory | `JournalOpenButtonsClickUseRestrictedUnelevatedShell` | `ok method=unelevated-shell` |

The production launcher permits only canonical paths below the current NetCat
store root, rejects reparse points, checks for an existing Medium-integrity
Explorer in the current session and uses its Shell COM automation. Clipboard is
only a bounded fallback (`fallback-copied`). A Windows VM must still record the
actual elevated caller and Medium-integrity shell evidence before release.
