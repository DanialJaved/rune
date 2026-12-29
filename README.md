<div align="center">

<img src="assets/rune.svg" width="88" alt="">

# Rune

**A fast, free, modern PDF reader for Windows.**

<a href="https://apps.microsoft.com/detail/9NH37840QDM6">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://get.microsoft.com/images/en-us%20dark.svg">
    <img src="https://get.microsoft.com/images/en-us%20light.svg" alt="Get Rune PDF Reader from the Microsoft Store" height="60">
  </picture>
</a>

[![CI](https://github.com/DanialJaved/rune/actions/workflows/ci.yml/badge.svg)](https://github.com/DanialJaved/rune/actions/workflows/ci.yml)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Leave a tip on Ko-fi](https://img.shields.io/badge/Leave_a_tip_on_Ko--fi-0069ad?logo=kofi&logoColor=white)](https://ko-fi.com/danialjaved)

<img src="docs/store-screenshots/01-reading-light.png" alt="Rune reading a 297-page document, with page thumbnails in the sidebar and the annotation toolbar in the header">

</div>

Windows never had a PDF reader that is fast **and** lightweight **and** modern-looking at the same time. SumatraPDF is legendary for speed but wears a 2009 UI. Edge and Acrobat are heavy. Okular's Windows port never quite feels native. Rune takes:

- the **speed** of SumatraPDF and Zathura: instant open, smooth scrolling through 1,000-page documents, a strict memory budget
- the **look of GNOME Papers**: one slim header bar, a floating zoom control, a big-thumbnail sidebar, rebuilt natively on Windows 11 with Mica, dark mode and tabs in the title bar
- a **keyboard-first** workflow: a command palette, full arrow and vim navigation, a shortcuts overlay (`F1`), every action reachable without the mouse

No account, no subscription, no telemetry, no ads. Rune contains no networking code at all.

|  |  |
|---|---|
| <img src="docs/store-screenshots/02-night-mode.png" alt="Rune in night mode, page colours inverted"><br>**Night mode** inverts page colours on the GPU, thumbnails included. | <img src="docs/store-screenshots/03-chapters.png" alt="Chapter list in the sidebar"><br>**Chapters** from the document outline, alongside thumbnails and your own bookmarks. |
| <img src="docs/store-screenshots/04-annotation-toolbar.png" alt="Highlighter colour, style and opacity options open under the toolbar"><br>**One toolbar for markup.** Pick a tool and its colours, size and opacity open beneath it. | <img src="docs/store-screenshots/07-signature.png" alt="Add a signature dialog with an imported photo, paper removed"><br>**Photograph a signature** on paper and Rune keys the paper out for you, on your machine. |

## Features

### Reading

- Tabs in the title bar, Chrome-style and lazy-loaded, so background tabs cost nothing until you show them
- Continuous virtualized scrolling with tile-based progressive rendering: a fast blurry pass first, then a crisp one. It stays steady even while you search and scroll a 1,000-page document at once
- **Hand** pans the page by default. Right-click a page or press **Shift+F10** to switch to **Select text** or **Highlighter**. Change the default for new tabs under **Settings → Reading**.
- **Settings → Help and feedback → Feedback / Request a feature** opens a public GitHub issue draft. Review it before submitting. Rune sends no documents or logs.
- Choose **Support Rune** at the bottom right of Home or in Settings to open [Ko-fi](https://ko-fi.com/danialjaved) in your browser. Tips are optional and unlock no features. A dismissible start-page reminder appears at most once a week, starting after seven days. Turn it off in Settings or choose **Don’t remind me again**.
- Open **Page layout** beside Fit page and Rotate. Choose **Single page** or **Two pages**. Turn off **Continuous scrolling** to read one page or spread at a time. Use the left and right arrows to turn pages. **Show cover separately** pairs pages 2 and 3. Rune remembers the layout for each recent document.
- Zoom 10–640% at the cursor from a floating pill, plus fit-width, fit-page and rotation. Pinch to zoom on touch and touchpad, `Ctrl` + scroll everywhere else
- Sidebar (`F9`, open by default) that switches between thumbnails, chapters and bookmarks
- Internal and web links, with back and forward history (`Alt` + arrows)
- The magnifier and `Ctrl+F` open **Document** search with page numbers and excerpts. Switch to **Commands** to keep the same query or press `Ctrl+K` to search actions directly.
- Night mode (`Ctrl+I`) for reading in the dark, fullscreen reading (`F11`) with normal controls, and presentation mode (`Ctrl+L`) for one slide at a time. Press `Esc` to return to reading.
- Presentations ask Windows to keep the computer and display awake. For ordinary reading, turn on **Keep the screen awake while reading** in Settings. Returning Home or minimizing Rune releases the reading request.
- A recent-documents homepage laid out as first-page thumbnails, and session restore that reopens your tabs at the exact scroll position
- Opens damaged PDFs gracefully, and streams 4 GB files without loading them into memory

### Markup

- Highlight, underline, strikeout, sticky notes and freehand pen, all written as standard PDF annotations that any reader can open
- Pen, highlighter, note, text, picture, sign and eraser sit together in the middle of the header. Pick one and its colours, size and opacity open right beneath it
- Drag the highlighter across text and keep marking passages. Click an existing highlight to outline all its lines and open a color toolbar. Right-click for the same edits, including custom color, opacity and deletion. Some older or imported highlights with custom appearances can only be viewed.
- Undo and redo (`Ctrl+Z` / `Ctrl+Y`) across annotations and page edits alike
- **Flatten a copy** creates a PDF with annotations and filled fields baked into each page while keeping the original editable.

### Typing and pictures

- **Type anywhere on a page** with the Text tool, whether or not there is anything there already: click, and a caret appears with a bar offering font, size, bold, italic, underline, alignment and colour. Every change lands on the words as you make it
- The usual chords work while you are typing, and **only** while you are typing: `Ctrl+B`, `Ctrl+I` and `Ctrl+U` for bold, italic and underline, `Ctrl+L` `Ctrl+E` `Ctrl+R` `Ctrl+J` to align, `Ctrl+Shift+>` and `Ctrl+Shift+<` to change the size. Press `Esc` and every one of them goes back to meaning what it means to the document. They work the same way in a form field
- What you type is **real PDF text**, not a picture of text. It stays crisp at any zoom, it is a few hundred bytes rather than a bitmap, and once flattened it is ordinary page text that search and copy find like any other
- **Place a picture** on a page from any PNG, JPEG, BMP, GIF or TIFF. Transparency is kept, and nothing is keyed out: a picture you chose deliberately lands exactly as it is. `Ctrl`+wheel sizes it before you drop it, and the plain wheel still scrolls so you can get to the right spot first
- Anything you place can be picked up again. Click it to select, drag to move, pull a corner to resize, `Delete` to remove. Pulling a text box's corner changes **the box**, not the type: the words re-flow to the new width at the size you chose

### Signing

- Draw a signature with the mouse or a pen, type it in a handwriting face, or photograph one on paper and import it. **Rune removes the paper for you**, so only the ink lands on the page instead of a white rectangle over your document
- Typed signatures use the handwriting fonts Windows already has, so nothing extra is downloaded and the app stays small
- The matting runs entirely on your machine. Nothing is uploaded and no online service is involved
- A semi-transparent preview follows the cursor so you can see exactly where it will land. `Ctrl`+scroll to size it, click to place it, then drag it or pull a corner handle if it isn't quite right. Resizing keeps the proportions, so your handwriting never comes out stretched
- Saved signatures are reusable and stay on your machine
- This is a *visible* signature, ink on the page like signing a printout, not a cryptographic one
- **Signature details** reads back what a digitally signed PDF claims: the signer's stated reason, time and format, and whether the signature covers the whole file. Rune does **not** verify signatures. It ships no cryptography and never calls a signature valid

### Forms

- Click a field and type. Text boxes, dropdowns, checkboxes and radio buttons all save back into the PDF
- Right-click a field for **Text appearance** to set the size and colour it fills in with, so your answers can stand apart from the printed form. `Ctrl+Shift+>` and `Ctrl+Shift+<` do the same from the keyboard
- `Ctrl+B` and `Ctrl+I` bold and italicize a field where the PDF carries that face. Where it doesn't, Rune says so rather than leaving you with a field that has quietly gone blank
- Standard AcroForm documents only. XFA forms, which some tax and government PDFs use, say so plainly instead of silently swallowing your typing
- Form JavaScript doesn't run, so auto-calculating fields keep what you type but won't recalculate

### Pages and keyboard

- Page editing in the thumbnail sidebar: multi-select, drag to reorder, `Delete`, and copy, cut and paste pages across open tabs. Drop a PDF onto the sidebar to insert its pages
- Right-click a thumbnail and choose **Insert blank page after**, or find the command with `Ctrl+K`. The page matches the preceding page size and supports undo and redo.
- Extract the pages you have selected to a new file, leaving the document you are reading untouched
- Command palette (`Ctrl+K`) with fuzzy filtering and go-to-page
- Shortcuts overlay (`F1`) listing every binding in two columns
- Bookmarks (`Ctrl+B`): name a page, jump back to it later, saved per document
- Vim-style keys (`j k h l`, `gg` / `G`, `p` / `n`) can be switched on in Settings
- Printing with live preview and page ranges
- **Share** the open document to another app through the Windows share sheet. Annotations you haven't saved yet go with it, as a copy, so your original file stays exactly as it was
- **Document properties** (`Ctrl+D`) that answer the questions people actually open it for: page size and paper name, which fonts the file uses and whether they travel with it, what the security settings permit, and where the file lives

The interface follows GNOME Papers' proportions, one compact header row with the rest tucked into a single menu, but every control is a native Windows 11 one.

### Touch

Rune works on a 2-in-1 held as a tablet, not just on a desk.

- **Drag to scroll, pinch to zoom.** A plain finger drag always moves the page, never a selection you didn't ask for
- **Press and hold to select a word**, then lift for the menu: highlight, underline, strikeout, copy. Press on the selection and drag to widen it across a sentence or a paragraph. A double-tap picks out a word too
- **Tap a form field and the keyboard comes up**, so a form can be filled in with no keyboard attached
- **Tap a tool's button again to put it away**, and press and hold anything you've placed to delete it
- Corner handles, links and form fields are all forgiving of a fingertip, without a mouse losing any of its precision
- Resting a palm while you draw with a pen won't leave a second stroke behind

## Keyboard shortcuts

Press `F1` in the app for the full list. The essentials:

| Action | Keys |
|---|---|
| Open in a tab | `Ctrl+O` or `Ctrl+T` |
| Next / previous tab | `Ctrl+Tab` / `Ctrl+Shift+Tab` |
| Close / reopen tab | `Ctrl+W` or `Ctrl+F4` / `Ctrl+Shift+T` |
| Go to page | `Ctrl+G` or `Ctrl+Shift+N` |
| Select current page text | `Ctrl+A` |
| Scroll / screen up-down | `↑` `↓` / `PgUp` `PgDn`, `Space` |
| Previous / next page | `←` / `→` or `Ctrl+PgUp` / `Ctrl+PgDn` |
| Jump ten pages | `Shift+PgUp` / `Shift+PgDn` |
| First / last page | `Home` / `End` or `Ctrl+Home` / `Ctrl+End` |
| Find / next / previous | `Ctrl+F` / `F3` / `Shift+F3` |
| Command palette / shortcuts | `Ctrl+K` / `F1` |
| Zoom in / out / 100% / fit page / fit width | `Ctrl++` / `Ctrl+-` / `Ctrl+1` / `Ctrl+0` / `Ctrl+2` |
| Night mode / sidebar | `Ctrl+I` / `F9` |
| Rotate right / left | `Ctrl+R` / `Ctrl+Shift+R` |
| Full screen / presentation / exit | `F11` / `Ctrl+L` / `Esc` |
| Bookmark page | `Ctrl+B` |
| Hand / select text | `Alt+H` / `Alt+V` |
| Underline / strike out selection | `Ctrl+U` / `Ctrl+Shift+X` |
| Rename selected bookmark | `F2` |
| Highlighter / sticky note | `Ctrl+Shift+H` / `Ctrl+6` |
| Highlight selection / pen | `Ctrl+H` / `Ctrl+E` |
| Save / save as | `Ctrl+S` / `Ctrl+Shift+S` |
| Copy / cut / paste (text or pages) | `Ctrl+C` / `Ctrl+X` / `Ctrl+V` |
| Undo / redo | `Ctrl+Z` / `Ctrl+Y` |
| Print / properties | `Ctrl+P` / `Ctrl+D` |
| Bold / italic / underline (while typing) | `Ctrl+B` / `Ctrl+I` / `Ctrl+U` |
| Align left / centre / right / justify (while typing) | `Ctrl+L` / `Ctrl+E` / `Ctrl+R` / `Ctrl+J` |
| Bigger / smaller text (while typing) | `Ctrl+Shift+>` / `Ctrl+Shift+<` |

Right-click a selection for underline and strikeout, or right-click anywhere to add a note. Click a signature, picture or text box you have placed to select it, then drag it, pull a corner to resize it, or press `Delete`. In the thumbnail sidebar, `Ctrl+C`, `Ctrl+X` and `Ctrl+V` act on **pages**; everywhere else they act on selected text.

## Install

<a href="https://apps.microsoft.com/detail/9NH37840QDM6">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://get.microsoft.com/images/en-us%20dark.svg">
    <img src="https://get.microsoft.com/images/en-us%20light.svg" alt="Get Rune PDF Reader from the Microsoft Store" height="60">
  </picture>
</a>

**The Store is the way to install Rune.** One click, automatic updates, and it registers itself as a PDF handler. Microsoft signs the package, so there is no certificate step and nothing for SmartScreen or Smart App Control to warn about. It installs from the Store app or [from the web](https://apps.microsoft.com/detail/9NH37840QDM6).

**winget**, if you prefer the terminal. Same Store package, same signature:

```
winget install --id 9NH37840QDM6 --source msstore --exact
```

**Portable:** if you want Rune without the Store, on a USB stick or on a machine where you can't install anything, grab `rune-vX.Y.Z-win-x64.zip` from [Releases](https://github.com/DanialJaved/rune/releases), extract it anywhere and run `Rune.exe`. No installation, no registry.

> The portable build is **not code-signed**. Machines with Smart App Control enabled will block it, and SmartScreen may warn on first run (choose "More info", then "Run anyway"). It also doesn't update itself, so check back here or use the Store build. And it isn't size-optimized: it carries the full self-contained .NET and Windows App SDK runtimes.

## Built with

| Layer | Choice |
|---|---|
| UI | WinUI 3 (Windows App SDK 2.x), C# on .NET 10 |
| PDF engine | [PDFium](https://pdfium.googlesource.com/pdfium/), the renderer Chrome uses (BSD-3-Clause / Apache-2.0), via [bblanchon/pdfium-binaries](https://github.com/bblanchon/pdfium-binaries) |
| Rendering | A Win2D virtualized canvas over an LRU tile cache, fed by a single render thread (PDFium is not thread-safe) through thin P/Invoke |

```
src/
  Rune.App/            WinUI 3 shell: tabs, viewer control, palette, print
  Rune.Engine/         document services, render scheduler, layout, search, state
  Rune.PdfiumInterop/  P/Invoke bindings over pdfium.dll
tests/
  Rune.Tests/          xUnit suite against a generated PDF corpus
```

## Building

.NET 10 SDK on Windows, no Visual Studio required:

```
dotnet build src/Rune.App/Rune.App.csproj -p:Platform=x64
dotnet test tests/Rune.Tests/Rune.Tests.csproj
```

The debug build is an unpackaged self-contained exe, so you can just run it.

## Roadmap

The [road to 1.0](docs/road-to-1.0.md) prioritizes lower memory use, responsive navigation and safer document handling. The next Microsoft Store release will be 1.0.

**Known limits:** form JavaScript needs a V8-enabled PDFium build; signature *validation* would need a cryptography stack Rune doesn't ship; bold and italic in a *form field* only work where the PDF already carries that face; the editor cannot show you an underline while you type it (it appears the moment the box closes); and a placed picture is stored at up to 1024 pixels along its longest edge.

## License

[GPLv3](LICENSE). Free forever, and derivatives stay free. Rune is built on PDFium (BSD-3-Clause / Apache-2.0), Win2D (MIT), the Windows App SDK and .NET (MIT); see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Rune makes no network requests and collects nothing, which [PRIVACY.md](PRIVACY.md) sets out in full.

### A note on the Microsoft Store

Rune is published on the Microsoft Store as **[Rune PDF Reader](https://apps.microsoft.com/detail/9NH37840QDM6)**, where it is covered by the Store's Standard Application License Terms. Those terms are generally considered incompatible with the GPL, so this deserves an explicit word:

Rune's own source is written entirely by its copyright holder, and its dependencies are permissively licensed (PDFium is BSD-3-Clause / Apache-2.0, Win2D and .NET are MIT), so there is no third-party copyleft code in it. As the sole copyright holder I can distribute my own work under whatever terms I choose, and I choose to make it available both under the GPLv3 here and through the Store for people who want automatic updates and one-click installation.

**This does not change anything about the GPLv3 grant.** The source in this repository is, and will remain, GPLv3: you may use, study, modify and redistribute it under those terms. The Store listing is an additional distribution channel, not a replacement, and every release is always available here as a portable download.
