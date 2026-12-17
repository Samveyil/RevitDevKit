# Changelog

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.1.1] - 2026-12-17

### Added
- Closing Script Editor, a tab or Revit offers to save the changed scripts.
- Elements in Revit warnings and errors are links in the console, in Quiet mode too: click to select.

### Fixed
- Script Editor and Add-in Explorer could close by themselves, with unsaved scripts, if a Revit tooltip was on screen when they opened.
- `Show` draws in the right colors in Revit 2026: red was blue, and faces were gray.
- **Refresh** on the Applications tab works in Revit 2025 and newer. If it fails, the ribbon stays as it was.
- Translated texts (`ru\MyAddin.resources.dll`) are used after **Refresh** on the Applications tab and for commands run from Add-in Explorer.
- Geometry passed to `Debug.WriteLine` is drawn in Revit 2025 and newer.
- A transaction cancelled in Revit's error dialog is reported in the console instead of passing as committed.
- A script's call stack shows line numbers in Revit 2024 and older, and they match the editor in all versions.
- Repeat Last clears the console when **Clear console** is on.
- Revit stays in front after Script Editor or Add-in Explorer is closed.
- Settings are saved even if another program holds the file for a moment.

## [1.1.0] - 2026-12-16

### Added
- Revit 2025, 2026 and 2027. Scripts there run on .NET 8 (2025, 2026) or .NET 10 (2027) with C# 13.
- Dark theme. It follows Revit 2024 and newer, or pick a theme in the new settings menu (the cog). The language and the scripts folder are set there too.
- Questions in scripts: `Pick`, `PickMany`, `PickPoint`, `Ask`, `Confirm`, `Choose`, `ChooseMany`.
- `Progress(...)` shows a progress bar with Cancel in Script Editor, `CheckCancel()` lets a long script be stopped. The console fills while the script runs.
- Errors are underlined while you type. Hover a name to see what it is, F12 or Ctrl+click goes to its declaration.
- Format code: Ctrl+K, Ctrl+D for the document, Ctrl+K, Ctrl+F for the selected lines.
- Click a printed element or `ElementId` in the console to select it in Revit.
- Column headers in `Table`: `Table(walls, ("Name", w => w.Name))`. `ExportCsv(...)` and the console's context menu save a table for Excel.

### Changed
- **Breaking:** scripts use BIMPlugins.ExtStorage 0.8.1, where `Mirror(plane)` returns the mirrored copies. See [its changelog](https://github.com/Samveyil/BIMPlugins.ExtStorage/blob/master/CHANGELOG.md).
- A failed run always opens the console pane. The bell menu's **Never** is now **Only on errors**.
- `Dump` prints a table. Long cells are cut on screen but copied whole.
- Messages in Script Editor's console wrap to the window width.
- Add-in Explorer reopens faster, on the same tab and in the same place.

### Fixed
- Commands whose DLL needs other DLLs from its folder run from Add-in Explorer.
- Startup reads `.addin` files with a quoted DLL path, such as Dynamo's.
- Another add-in's older libraries no longer break Script Editor.

## [1.0.0] - 2026-11-24

### Added
- Russian interface. DevKit follows the language of Revit.
- Settings are kept between Revit sessions.
- Undo and redo buttons in Script Editor.
- `Tx(doc, "Name", () => ...)` for a document other than the active one.
- A choice of when a run opens the console pane.

### Changed
- A DLL itself can be selected in Add-in Explorer, for the toolbar and Ctrl+R.
- Enter on a line with only indentation leaves it empty.

### Fixed
- Add-ins with other versions of MaterialDesign and AvalonEdit no longer clash with DevKit.
- False load errors next to Dynamo.
- Ctrl+C, Ctrl+V and Delete in DevKit windows no longer act on the model.

Older versions are on the [Releases](https://github.com/Samveyil/RevitDevKit/releases) page.

[1.1.1]: https://github.com/Samveyil/RevitDevKit/compare/v1.1.0...v1.1.1
[1.1.0]: https://github.com/Samveyil/RevitDevKit/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/Samveyil/RevitDevKit/compare/v0.9.3...v1.0.0
