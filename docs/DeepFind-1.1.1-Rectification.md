# DeepFind 1.1.1 — unreleased rectification candidate

Source: [DeepFind 1.1.0 — Rectification required](https://www.figma.com/design/je6TbI2MXjZg2Z0XruA5jE/DeepFind-1.1.0---Rectification-required), 10 captures and 20 unresolved user comments, retrieved 2026-11-29. All comments remain open until runtime acceptance. The published 1.1.0 release is not changed.

## Acceptance checklist

| Figma comment IDs | Requirement | Implementation | Windows acceptance |
| --- | --- | --- | --- |
| 2026752807, 2026753343, 2026753615, 2026753579 | No automatic source reconciliation after the initial index; completed and interrupted restarts idle; Update now controlled by user | Tracking journal distinguishes never-started, pending, completed; scheduler and watchers removed; explicit update remains | Recovery: unchanged journal across interrupted and completed restart; manually resume and compare results. Network and local mutations require Update now. |
| 2026753149 | Show actual progress when initial or explicitly requested scan runs | Existing progress and completion reporting retained; bottom status separated from controls | Initial, manual update, pause/resume, rebuild and completion captures |
| 2026752877, 2026753162 | Sort works with ordinary mouse click | Native WPF ComboBox template restored | Mouse opens popup, selection changes actual first result for eight sort options |
| 2026752950, 2026753177 | Page size works with ordinary mouse click (Windows 10 and 11) | Native ComboBox; persisted size and page reset retained | Mouse opens and selects 100, keyboard selects other sizes; verify counts and persistence |
| 2026752976 | Caret does not overlap search hint | Hint visible only when empty and unfocused, text inset | Focus / typing / clear / unfocus visually inspect |
| 2026753036, 2026753197 | Cohesive toolbar heights and consistent dropdown indicators | Common 32-unit minimum height and 13-unit type; downward View chevron; reserved Sort width | Inspect normal and minimum window, light/dark and scaling |
| 2026752921 | Pagination does not jump with Searching label | Reserved widths for count and page label; full text tooltip | Compare PageSize bounds across page transitions |
| 2026752856, 2026753496 | Settings on top right, renamed Settings | Responsive header action group; existing automation ID retained | Actual click opens Settings; minimum width control bounds |
| 2026753519, 2026753434 | One-click Light/Dark switch on main screen; no broken appearance selector in Settings | Persisted theme action, immediately applies palette; current system theme honored until user selects a mode | Click light/dark/light; verify persisted choice and restart |
| 2026753257, 2026753315 | Flat settings tabs, no clipped tab/buttons | Underline selection, auto-sized header and padding, unchanged tab navigation | Click all tabs; capture all at minimum size |
| 2026753086 | Use provided DeepFind brand icon | Original ICO embedded in EXE, window resources, MSI ARP and Start Menu; desktop link already uses EXE | Inspect new MSI, captions, taskbar, installed apps, shortcuts |
| Additional approved requirement | Developer and version in lower-left Settings footer | Actual assembly version and Developed by Codebustle, all tabs | Assert both labels and inspect minimum size |

## Behavior decision

The first initial index is triggered automatically on the first configured source selection, or for a genuinely new index. Subsequent starts use the stored index even after an interrupted scan. Update now checks all selected sources; resume, retry and confirmed rebuild remain deliberate user actions. Settings changes prune excluded/removed records locally and require an explicit source update for added folders or changed extraction rules. No watcher or periodic source scan runs. The old interval fields remain in the serialized model solely for compatibility with older settings; they are not used. Explicit corruption recovery authorization still rebuilds the damaged index. A clean existing index is labeled as saved, not asserted up to date before a manual check.

## Verification gate

- Portable source-contract checks: RED 4/4 failing on the 1.1.0 baseline; GREEN 4/4 after implementation. XML and workflow YAML parse; Git diff whitespace check passes. These checks do not establish visual appearance or runtime function.
- New native acceptance scenarios use guarded actual pointer clicks for dropdown opening, a page-size selection, theme toggle, Settings, tabs and Update now; retain keyboard selection and result checks. Existing scenarios continue to cover search, page boundaries, formats, network/disconnected permissions, corruption, source preservation, installation/uninstallation, upgrade and repair. Updated expected indexing policy is tested by reading the disposable tracking journal before/after restart, not by trusting UI text alone.
- Candidate version 1.1.1 is not a release. Require actual Windows build/MSI, all automated tests, the Windows 11 QA environment, runtime visual inspection of light/dark at supported sizes, Windows 10 compatibility checks and the provided 20-comment ledger before publication. Pending checks remain pending, not passed.

### First candidate rendered review

[Build #74](https://github.com/codebustle/DeepFind/actions/runs/46219982744), commit `c514f0b`: solution build and 20 .NET tests succeeded; candidate MSI created. The actual dark results screenshot revealed pale legacy ComboBox backgrounds with nearly invisible light text, despite native click success; minimum main screenshot showed the navigation buttons split over different rows. The next revision removes the explicit/implicit ComboBox style override so WPF Fluent ThemeMode can provide the proper dark template, groups paging controls, and adds sampled rendered dark-surface checks. These changes require a fresh Windows run and visual inspection.
