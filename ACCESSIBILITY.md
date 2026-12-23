# Accessibility

RNX Cache Cleaner should be usable by as many people as possible. This page describes what is supported today, the known limitations, and how to report a barrier.

## Supported environments

- Windows 10 and Windows 11 (x64). It is a desktop app built with WPF on .NET 10.
- It follows Windows display scaling (DPI) and can be resized down to a minimum window size.
- 6 languages: English, Spanish, Russian, German, French and Chinese. The language can be changed at any time from the bottom left of the window.

## What RNX offers

- **Dark and light themes**, with a selectable accent colour.
- **Animations can be reduced or turned off** in Settings → Appearance.
- **Search with Ctrl+K** to jump to any page without going through the menus.
- **Keyboard**: standard controls (buttons, switches, text boxes, lists) can be reached with Tab and used with the keyboard.
- Texts explain what each option does and what it changes, and risky actions ask for confirmation first.
- Notices appear inside the app and are also written to the log (Settings → Activity → Log), so nothing important depends on a pop-up that disappears.

## Known limitations

- **Screen readers**: support is partial. Some custom elements (game tiles in Steam achievements, charts, the HUD preview) do not expose full names or values to assistive technology yet.
- **Colour**: some states are shown mainly with colour (for example, protected achievements in red or risk levels). Most of them also have a text label, but not all.
- **Keyboard**: a few custom elements, such as the game tiles and some drop-down menus, are easier to use with a mouse.
- **The in-game HUD** is a visual overlay and is not readable by screen readers.

## Reporting a barrier

If something is hard or impossible to use with your setup, please open an [issue](https://github.com/Ren0X1/CS2-Cache-Cleaner/issues/new?template=bug_report.yml) and include:

- What you were trying to do and where in the app.
- The assistive technology or setting you use (for example NVDA, Narrator, high contrast, keyboard only, display scaling).
- Your RNX and Windows versions.

Accessibility problems are treated as bugs and fixed in the regular releases.
