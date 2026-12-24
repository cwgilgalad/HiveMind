# HiveMind clickable mockups

These pages are the Phase 0 design check from spec section 6.9: clickable mockups of the main
window, Search everything and Pending changes. They exist for the short usability test in
[`docs/ux/usability-test-plan.md`](../../docs/ux/usability-test-plan.md), and they're the visual
direction Phase 1's UI starts from (decision R85).

They are mockups, not product code. Nothing here reads or writes the registry, and none of it ships.

## Open them

Open `index.html` in a current browser straight from disk (double-click it). There is no server,
build step, framework or network request. The three pages share one stylesheet and one script.

| Page | Spec | What it shows |
|---|---|---|
| `index.html` | 6.2, 6.4 | Tree, the W32Time value list with the `DelayedAutostart` ghost row, and the Inspector for `Start` (allowed values, risk badge, "takes effect after a service restart", source chips, Notes/History/Details) |
| `search.html` | 6.3, 6.6 | Search everything for `tls`: filter chips, the SETTINGS meaning section, KEYS AND VALUES with a streaming counter and Stop, the access-denied InfoBar and "Why was this denied?" |
| `pending.html` | 6.5, 6.6 | Pending changes (3): type-aware diff rows with risk, the subtree delete in full, Note / ticket, "Apply (admin)" with the shield, and the elevated session afterwards |
| `styles.css` | 6.9, 6.10 | Light and dark tokens (both checked for WCAG AA 4.5:1), focus ring, reduced motion |
| `app.js` | 6.8, 6.11 | Menus, shortcuts, tooltips, tree and grid keyboard models, staging, toasts, teaching tips |

All the data is made up: `CONTOSO\admin`, `WS-0142`, Contoso keys and `CHG-10xx` tickets.

## What works

- **Search:** `Ctrl+K`, the "Search everything" box or Edit > Search everything opens `search.html`.
  The result count starts streaming 2.5 s after the page loads; Stop ends it and keeps the results.
- **Review:** the pending tray in the status bar, `Ctrl+Shift+Enter` or Edit > Review and apply
  opens `pending.html`. "Apply (admin)" shows the toast "Applied 3 changes &middot; Undo", switches
  the status bar to "Elevated session" and enables Tools > Drop admin rights.
- **Back:** `Escape`, the Back button, Go > Back or the "Back to W32Time" link returns from the
  search and pending pages. If a menu or tooltip is open, Escape closes that first.
- **Staging on `index.html`:** pick a value in the Inspector or the inline drop-down, or click the
  ghost row. The tray count follows. `Ctrl+Z` undoes the last staged edit. History > Revert stages
  the opposite of yesterday's change.
- **Theme:** follows the system (`prefers-color-scheme`). The title-bar button and View > Theme
  (System, Light, Dark) override it and remember the choice in `localStorage`
  (`hivemind-mockup-theme`). If storage is blocked, the choice lasts for the page only.
- **Inspector and status bar:** View > Inspector (`Ctrl+I`), the address-bar Inspector button and
  View > Status bar collapse and restore them.
- **Help:** Help > Show teaching tips again runs the four first-run tips from spec 6.11.
  Help > Why was this denied? opens the explanation on the search page.
- **Everything else** shows a short toast, "Not wired up in the mockup: *command*", that goes away
  on its own and does not take focus.

## Keyboard and accessibility

- `F10`, or pressing and releasing `Alt`, focuses the menu bar. `Alt` + the underlined letter opens
  that menu. Left/Right move between menus, Up/Down between items (disabled items are skipped but
  still announced), Right opens a submenu, Left closes it, Enter or Space runs an item, and Escape
  closes one level and returns focus to where it was.
- The tree, value grid and Inspector tabs follow the WAI-ARIA tree, grid and tabs patterns
  (arrows, Home, End, Enter).
- Every control has a visible focus ring. Icon-only buttons have an `aria-label`. Risk, diff kind
  and admin need are always an icon plus text, never color alone.
- Tooltips use `role="tooltip"` and `aria-describedby` (never `title`). They appear after about
  half a second on hover and at once on keyboard focus, stay while the pointer is over them, and
  `Escape` hides them without moving focus. They flip and stay inside the window.
- Animations use only opacity and transform, and switch off under "reduce motion".

## Screenshots

`screenshots/` holds ten PNGs at 1440 x 900, device scale 2, in light and dark:

| File | Shows |
|---|---|
| `index-light.png`, `index-dark.png` | The main window |
| `search-light.png`, `search-dark.png` | Search everything |
| `pending-light.png`, `pending-dark.png` | Pending changes |
| `index-menu-light.png`, `index-menu-dark.png` | Edit menu open with its New submenu |
| `index-tooltip-light.png`, `index-tooltip-dark.png` | A keyboard-focus tooltip on Back and a hover tooltip on the ghost row |

The pages only ever show one tooltip at a time. For the tooltip pictures, `screenshot.cjs` copies the
first tooltip into a static, `aria-hidden` element before hovering the ghost row, so both fit in one
picture.

Playwright is needed only to regenerate the screenshots, and it is not a dependency of this
repository. Install it anywhere outside the repo, then run from the repo root:

```sh
NODE_PATH=<dir>/node_modules PLAYWRIGHT_BROWSERS_PATH=<dir>/browsers node design/mockups/screenshot.cjs
```

The script opens the pages over `file://` with the light and dark color schemes emulated. It
fails with exit code 1 on any console error, page error, request that is not `file://`, page load
(`loadEventEnd`) over 1000 ms, or menu or tooltip state it cannot reach, and it prints each page's
load time. The PNGs here were made with Playwright 1.65.1 (Apache-2.0) and its Chromium.

## Menus

The menu bar keeps regedit's menus and access keys where they exist, and adds Go and Tools. Every
command from the spec 6.8 keyboard table and every feature in spec 6.2 to 6.7 and 6.11 is reachable
from a menu. The phase column says when the command arrives (spec section 10); the mockup itself
shows no phase labels.

Wired up in the mockup: Edit > Undo staged edit (on `index.html`), Edit > Search everything,
Edit > Review and apply, View > Inspector, View > Status bar, View > Theme, Go > Back (on the search
and pending pages), Go > History, Tools > Drop admin rights (after Apply), Help > Show teaching tips
again and Help > Why was this denied?

| Menu | Item | Shortcut | Spec section | Phase |
|---|---|---|---|---|
| File | New tab | `Ctrl+T` | 6.2, 6.8; NAV-02 | 1 |
| File | Close tab | `Ctrl+W` | 6.8; NAV-02 | 1 |
| File | Import... |  | 6.5; SAFE-05 | 1 |
| File | Export... | `Ctrl+E` | 6.8; IO-01 | 1 |
| File | Export as > Registry file (.reg)... |  | IO-01 | 1 |
| File | Export as > CSV... |  | IO-02 | 1 |
| File | Export as > JSON... |  | IO-02 | 1 |
| File | Export as > XML... |  | IO-02b | 2 |
| File | Export as > HTML report... |  | IO-02b, IO-05 | 2 |
| File | Export as > PowerShell script... |  | IO-03 | 2 |
| File | Export as > C# code... |  | IO-03 | 2 |
| File | Load hive... |  | OFF-04 | 1 |
| File | Unload hive |  | OFF-04 | 1 |
| File | Open hive file (read-only)... |  | 7.7; OFF-03 | 2 |
| File | Open offline installation... |  | 7.7; OFF-05 | 2 |
| File | Connect network registry... |  | 7.11; REM-01 | 2 |
| File | Disconnect network registry |  | 7.11; REM-01 | 2 |
| File | Print... |  | IO-05 | 2 |
| File | Exit | `Alt+F4` | regedit parity | 1 |
| Edit | Undo staged edit | `Ctrl+Z` | 6.5, 6.8; SAFE-03 | 1 |
| Edit | Redo staged edit | `Ctrl+Y` | 6.5, 6.8; SAFE-03 | 1 |
| Edit | New > Key |  | EDIT-04 | 1 |
| Edit | New > String value |  | EDIT-01 | 1 |
| Edit | New > DWORD (32-bit) value |  | EDIT-01 | 1 |
| Edit | New > QWORD (64-bit) value |  | EDIT-01 | 1 |
| Edit | New > Binary value |  | EDIT-01 | 1 |
| Edit | New > Multi-string value |  | EDIT-01 | 1 |
| Edit | New > Expandable string value |  | EDIT-01 | 1 |
| Edit | Modify... |  | 6.4 (typed editors); EDIT-02, EDIT-03 | 1 |
| Edit | Modify raw... |  | 6.4 (Edit raw) | 1 |
| Edit | Edit as text... |  | EDIT-07 | 2 |
| Edit | Rename | `F2` | 6.8; EDIT-04 | 1 |
| Edit | Delete | `Del` | 6.8; EDIT-04 | 1 |
| Edit | Copy | `Ctrl+C` | EDIT-05 | 1 |
| Edit | Paste | `Ctrl+V` | EDIT-05 | 1 |
| Edit | Copy path | `Ctrl+Shift+C` | 6.8; NAV-07 | 1 |
| Edit | Copy path as > Short path (HKLM\\...) |  | 6.8; NAV-07 | 1 |
| Edit | Copy path as > Full path (HKEY_LOCAL_MACHINE\\...) |  | 6.8; NAV-07 | 1 |
| Edit | Copy path as > PowerShell path (HKLM:\\...) |  | 6.8; NAV-07 | 1 |
| Edit | Copy path as > .reg file header |  | 6.8; NAV-07 | 1 |
| Edit | Copy path as > Native path (\\REGISTRY\\...) |  | 6.8; NAV-07 | 1 |
| Edit | Copy path as > reg.exe path |  | 6.8; NAV-07 | 1 |
| Edit | Copy path as > Escaped for code |  | IO-04 | 2 |
| Edit | Permissions... |  | SEC-01 | 1 |
| Edit | Find... | `Ctrl+F` | 6.3, 6.8 | 1 |
| Edit | Find next | `F3` | 6.8 | 1 |
| Edit | Search everything... | `Ctrl+K` | 6.3, 6.8; SRCH-01 | 1 |
| Edit | Review and apply... | `Ctrl+Shift+Enter` | 6.5, 6.8; SAFE-02 | 1 |
| Edit | Save pending changes as file... |  | 6.5; SAFE-12 | 2 |
| Edit | Discard pending changes... |  | 6.5; SAFE-02 | 1 |
| View | Inspector | `Ctrl+I` | 6.4, 6.8; GUIDE-01 | 1 |
| View | Status bar |  | 6.1, 6.2 | 1 |
| View | Expert mode |  | 6.1; VIEW-06 | 1 |
| View | Columns... |  | 6.2; VIEW-01 | 1 |
| View | Font... |  | 6.9; VIEW-06 | 1 |
| View | Density > Compact |  | 6.9; VIEW-06 | 1 |
| View | Density > Comfortable |  | 6.9; VIEW-06 | 1 |
| View | Theme > System |  | 6.9; UX-01 | 1 |
| View | Theme > Light |  | 6.9; UX-01 | 1 |
| View | Theme > Dark |  | 6.9; UX-01 | 1 |
| View | Registry view > 64-bit |  | NAV-08 | 1 |
| View | Registry view > 32-bit (WOW6432Node) |  | NAV-08 | 1 |
| View | Native namespace (\\REGISTRY) |  | NAV-10 | 2 |
| View | Split view |  | VIEW-07 | 2 |
| View | Expand all below | `Num *` | 6.8 | 1 |
| View | Refresh | `F5` | 6.8; NAV-09 | 1 |
| Go | Back | `Alt+Left` | 6.8; NAV-05 | 1 |
| Go | Forward | `Alt+Right` | 6.8; NAV-05 | 1 |
| Go | Parent key | `Alt+Up` | 6.8; NAV-05 | 1 |
| Go | Address bar | `Ctrl+L`, `Alt+D` | 6.8; NAV-03, NAV-04 | 1 |
| Go | Go to anything... | `Ctrl+P` | 6.8; SRCH-13 | 2 |
| Go | Command palette... | `Ctrl+Shift+P` | 6.1, 6.8; NAV-11 | 1 |
| Go | Next tab | `Ctrl+Tab` | 6.8 | 1 |
| Go | Previous tab | `Ctrl+Shift+Tab` | 6.8 | 1 |
| Go | Sources > This PC |  | 6.2 | 1 |
| Go | Sources > Remote machines |  | 7.11; REM-01 | 2 |
| Go | Sources > Offline hives and installations |  | 7.7; OFF-03, OFF-05 | 2 |
| Go | Sources > Snapshots |  | SAFE-08 | 2 |
| Go | History |  | 6.5; SAFE-04 | 1 |
| Favorites | Add to favorites... | `Ctrl+D` | 6.8; NAV-06 | 1 |
| Favorites | Remove from favorites |  | NAV-06 | 1 |
| Favorites | Organize favorites... |  | NAV-06 | 1 |
| Favorites | Import regedit favorites... |  | 6.11; NAV-06 | 1 |
| Favorites | Services | `Ctrl+1` | 6.8; NAV-06 | 1 |
| Favorites | TLS 1.0 Server | `Ctrl+2` | 6.8; NAV-06 | 1 |
| Favorites | Explorer Advanced | `Ctrl+3` | 6.8; NAV-06 | 1 |
| Favorites | Save search as smart folder... |  | 6.3; SRCH-09 | 2 |
| Favorites | Organize smart folders... |  | 6.3; SRCH-09 | 2 |
| Tools | Record changes... | `Ctrl+R` | 6.7, 6.8; REC-01, REC-02, REC-03 | 3 |
| Tools | Open capture... |  | 6.7; REC-04 | 3 |
| Tools | Take snapshot... |  | SAFE-08 | 2 |
| Tools | Restore from snapshot... |  | SAFE-09 | 2 |
| Tools | Create restore point... |  | SAFE-10 | 2 |
| Tools | Compare... |  | CMP-01 | 2 |
| Tools | Permissions Studio... |  | SEC-02 | 3 |
| Tools | Weak permissions audit |  | SEC-03 | 3 |
| Tools | Startup entries |  | SEC-05 | 3 |
| Tools | Who touches this key? |  | SEC-07 | 3 |
| Tools | Space analyzer |  | UX-08 | 3 |
| Tools | .reg workbench... |  | OFF-01 | 2 |
| Tools | Show equivalent command |  | DEV-03 | 2 |
| Tools | Knowledge packs... |  | 7.6; GUIDE-08 | 2 |
| Tools | Drop admin rights |  | 6.6; PRIV-01 | 1 |
| Tools | Settings... |  | UX-11 | 1 |
| Help | Keyboard shortcuts |  | 6.8; UX-02 | 1 |
| Help | Show teaching tips again |  | 6.11; UX-04 | 1 |
| Help | Why was this denied? |  | 6.6; PRIV-04 | 1 |
| Help | Help topics | `F1` | regedit parity | 1 |
| Help | About HiveMind |  | regedit parity | 1 |
