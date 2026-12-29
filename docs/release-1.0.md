# Rune PDF Reader 1.0 release candidate

## What's new

- Pressing and holding Rune on Home keeps the document hidden until you click. The recent document hover highlight is centred.
- Press F1 for shortcuts that wrap and switch to a single column in narrow windows. Zoom controls use smaller rounded corners and the hand cursors include multiple display scales.
- Choose **Support Rune** at the bottom right of Home to leave an optional tip on Ko-fi in your browser. This leaves your reminder preference unchanged.

- Keep the toolbar on one row. In narrower windows, use the three-dot menu for more editing tools. When space gets tight, the menu holds all seven tools and additional reading controls.

- Read single pages or facing spreads, with an optional separate cover. Switch between continuous scrolling and one spread at a time.
- Search the document or find a command in the same panel. Jump to pages and return to your last position.
- Open another PDF from Explorer in a tab. Move a tab to a separate window and restore window size on the next launch.
- Adjust a highlight's colour, resize a picture with a preview, and append or extract selected pages. The Text tool adds annotations and leaves existing paragraphs intact.
- Rune releases hidden tabs' rendering surfaces and stages saves beside the destination to protect the existing file if writing fails.
- Thanks to Gabriel Rolim for the Explorer activation and startup work in #19 and #20.

## Local review only

Build the portable and Store artifacts using PROJECT.md sections 8 and 8b with the app's .NET 10.0.16 runtime reference. Use PDFium 162.0.8244. Its form editor handles Ctrl+A through key down. Never distribute a diagnostic build. The portable ZIP is unsigned. The Store signs accepted uploads.

Before release, review the live listing, refresh screenshots, publish the revised privacy policy with approval, and check clean installation, upgrade and Explorer file association on a Store test system. Check real middle-button dragging (#15), portrait rendering (#17), the topmost tab pixels (#21), touchpad pinch release (#23), touch, pen and native ARM64. Repeat mixed-content long sessions, printing, presentation idle and cross-reader editing checks. Keep release approval separate from testing.
