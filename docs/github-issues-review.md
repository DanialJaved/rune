# Community issue and PR review (December 2026)

This branch addresses the seven issue reports in the original WinUI Rune repository. It is a review branch, not a Store release. The Rune Rust project is separate.

| Issue | Change | Verification / remaining check |
| --- | --- | --- |
| #15 | Configurable middle-button grab panning with capture, cancellation and clamping. | Unit tests pass. Physical middle-button hold-and-drag still needs a device run. |
| #16 | Save normal bounds and maximized state separately; clamp to the available monitor; move before resizing to avoid repeated DPI scaling. | Mixed-DPI secondary-monitor runtime check: normal 1300 x 900 at the saved position, maximized startup and restored normal bounds verified. |
| #17 | Use actual viewport dimensions and a bounded shared-device overlay for Win2D-reported missing bands. | Coverage tests and taller 1600 x 1152 secondary-screen page-boundary scrolling passed. Exact portrait-monitor case needs verification. |
| #18 | Integrate PR #19 with activation queue, per-profile instance isolation, settings and failure safeguards. | New process opening a second PDF exits and opens another tab in the existing development window; packaged Explorer association remains a release gate. |
| #21 | Remove top tab header padding only when maximized. | Tab selection works at 5 pixels from the top; outermost 1–3 pixels remain unverified/unresponsive. Avoid risky native frame changes. |
| #22 | Allow re-clicks through annotation flyouts and clear stale options on switching. | Current development window: pen, highlighter, sticky note, signature chooser and eraser re-click checks passed. |
| #23 | Retain layout proportions through zoom preview and rebase, relative limits and guarded asynchronous reset. | Zoom and layout tests pass; actual touchpad pinch release needs a physical input test. |

PRs #19 and #20 originated with Gabriel Rolim. Their commits have been incorporated with author attribution preserved; follow-up hardening and current-development compatibility changes are separate. A bare launch restored two saved tabs; launching a specific PDF restored only that PDF. Runtime tests used bundled synthetic PDFs, disposable profiles and the secondary screen. No Store package, release tag or Rust changes.

Validation: 466 automated tests passed on the clean review base; 540 passed on the separate current WinUI development snapshot. The current development snapshot also built x64 with zero warnings and errors. The review branch is intentionally limited to issue fixes and does not publish the separate unfinished development snapshot.
