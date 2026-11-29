# AppAuditor Audit — DeepFind 1.1.0 rectification

## Audit summary

| Field | Details |
| --- | --- |
| Revision | Published source `1510f56`; rectification scope, before proposed changes |
| Platform / environment | WPF .NET 10 Windows desktop; MSI x64; Linux source inspection; supplied Windows 10/11 observations |
| Date | 2026-11-29 |
| Specification | Figma rectification comments and `docs/Soft-Windows-V2.md`, `docs/V3-QA-Matrix.md`; newer user comments supersede auto-update behavior |
| Scope | Focused regression and source audit of reported defects; whole-application readiness not certified |
| Status | **Failed** — confirmed automatic startup/periodic reconciliation conflicts with updated requirements; supplied reports of inaccessible dropdowns require native reproduction |

## Findings summary

| Classification | Confirmed | Unconfirmed risks | Improvements |
| --- | ---: | ---: | ---: |
| Critical | 0 | 0 | — |
| Major | 1 | 1 | — |
| Minor | 3 | 0 | — |
| Improvement | — | — | 2 |
| Suggestion | — | — | 0 |

## Coverage and evidence

| Area | Method | Result |
| --- | --- | --- |
| Manual index and startup | Trace MainViewModel.StartAsync, Tick, RefreshWatchers, TrackingStore, IndexCoordinator | Defect |
| Sort/page-size controls | User test reports and XAML template; UIA helper Expand/Select bypasses physical clicks | Not Verified independently |
| Search and layout | Supplied Figma captures, source template, dynamic WrapPanel text | Defect |
| Theme and settings navigation | User comments and main/settings XAML | Defect under updated requirement |
| Data/search integrity | Existing engine/coordinator code and tests; source change limited to orchestration, retain pruning and explicit corruption recovery | Not Verified in current Windows build |
| Performance | Redundant startup scans and watchers source-confirmed; remove automatic work; no benchmark | Defect; measurement Not Verified |
| Security/dependencies | No intrusive testing; existing local index exclusions, source preservation and dependency scan remain; release-wide independent review not performed | Not Verified |

## Visual/UI audit

Supplied screenshots show a compact search and result toolbar with settings at the opposite end of the window. On Settings capture pages, active tab is boxed and cut against the content top. The user identified inconsistent control styling and overlap of caret/hint; native render and actual click verification on the new revision are mandatory. See VisualAuditor report. No candidate visuals have been accepted.

## Detailed findings

- **AA-001 — Major, source-confirmed:** `MainViewModel.StartAsync` begins reconciliation at every launch, `Tick` starts due roots and watcher bursts. This prevents user control and consumes source/network resources even if not needed. Change to initial-index-only startup, manual updates and durable pending status. Regression: restart after partial and completed work without changing journal.
- **AA-002 — Potential Major, supplied evidence:** `SoftComboBox` custom toggle/popup is reported unresponsive on Windows 10 and 11. `WindowsUiHelpers.Select-Combo` uses `ExpandCollapsePattern.Expand()` and keyboard/UIA selection, so prior passing tests do not prove actual pointer interaction. Restore framework template; verify real opening and actual selected results; exact cause of input failure not independently proven on the baseline.
- **AA-003 — Minor, source-confirmed and supplied:** dynamically changing ResultCount in WrapPanel moves page controls. Reserve count and page-label regions; compare bounds and results during pagination.
- **AA-004 — Minor, source-confirmed and supplied:** search hint shown when empty even with focus; caret overlaps hint. Hide hint while focused, inset text, exercise focus/clear.
- **AA-005 — Minor, supplied:** settings tabs appear boxed and clipped. Flat navigation with auto-sized header; verify on actual Windows at minimum size and scaling.
- **AA-006 — Improvement, user-approved:** relocate and rename Settings, move theme selection to immediate main-screen action; preserve theme persistence.
- **AA-007 — Improvement, user-approved:** embed delivered icon and version/developer footer; inspect installed surfaces.

## Not verified / required follow-up

| Item | Environment | Verification |
| --- | --- | --- |
| Full runtime, UI and installer | Windows 11 x64; also Windows 10 x64 for reported clicks | Install candidate, exercise actual mouse, keyboard, minimum/default/maximized sizes, both themes, DPI, upgrade 1.1.0, all existing tests |
| Source update, offline and partial recovery | Disposable local/UNC folders with pending SQLite journal | Change originals while running/closed, check no automatic update; manually reconcile, verify originals and results; interrupt then restart and resume |
| Performance and security | Representative Windows source dataset and full build dependency scan | Compare startup with large saved index and no source traversal; review dependency scan and logs; no release-wide assurance until verified |

## Assessment

The released baseline fails the updated manual indexing requirement. User's direct observations must carry into acceptance. See the rectification ledger for every comment; no comment should be marked resolved until the corresponding runtime evidence exists.
