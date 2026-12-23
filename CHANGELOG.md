# Changelog

## v1.5.0 - 2026-12-23

The first release since v1.2.1: it includes everything from the 1.3 and 1.4 versions, which weren't released on GitHub.

### Added
- **Acorn Atom** as a fourth system, with its own folders and settings
  - Atom tapes made in the Atom's own format (300 baud), from .atm files, Atom .uef files and the extension-less ATM files used by AtoMMC collections
  - Shows the exact command to type for each game (`LOAD"NAME"` for BASIC, `*RUN"NAME"` for machine code)
  - **Atom Fast Load**: a small loader at normal speed, then the game at Fast, Turbo or Ultra speed, starting by itself; BASIC games start with TOP set; titles in several parts load all in one go
  - Ultra is the default speed, and each game can have its own (Edit Mode: the **Load:** box or the right-click **Fast Load** menu)
  - Reads the **Atom Software Archive** from its own menu, wherever it sits in the games folder: titles, publishers, genres, memory and ROM needs, and the commands for titles in parts
  - Tape stops by itself between parts at normal speed, and says what to type next
  - **RAM** column and filter, a **Runs on a 12K Atom** view, and RAM in Edit Details and the right-click menu
  - **Invert Signal**, on by default for the Atom
- **BBC Model B** and **BBC Master** as separate systems alongside the **Electron**, each with its own Games, Images, Manuals, Info and Settings folders, chosen from the **System** menu
- **Download Game Info and Pictures** from the Complete BBC Micro Games Archive (bbcmicro.co.uk) and Wikipedia, in the background, only filling in what's missing; also for just the selected games
- **Info** folder and editable info box, with Year, Publisher and Genre columns
- **Edit Details** window, **Genres** (including your own), **Favourites** and the view list
- **Manual viewer** for PDF, text, web pages and pictures, with several manuals per game
- **Import Games From Folder** and **Import Manuals From Folder** (Edit Mode)
- **Move Info From Manuals Folder** for info files from earlier versions
- Pictures can be dragged straight from a web page
- Multi-select with Shift-click and Ctrl-click
- **Tape progress bar** with percentage and time left while playing
- Blocks and load time shown before you press Play
- **Sine Wave Output** (Electron and BBC) and **Short Leader (Test)** in the System menu, kept per system
- New built-in Help covering every feature, including connecting each machine and an Acorn keys reference
- About box lists all four machines and credits the Atom Software Archive

### Changed
- Delete now sends the game and its picture, info and manuals to the Recycle Bin together; Rename and Move carry them with the game
- Tape counter reads "Block x of y" and counts from 1
- Game info lives in the Info folder; the Manuals folder is for manuals only
- Settings are per system; on first start, existing games from v1.2 are assigned to the machine you choose and the old settings file is kept as `settings_v1.2.txt`

### Removed
- Instructions.txt (replaced by the built-in Help)

## v1.2.1 - 2025-06-01

### Bug Fixes
- Resolved issue where the UI did not return to the last selected game in v1.2.0.

### Improved

- Removed DeleteTempFiles.bat; temporary file cleanup is now handled directly by Form1.vb.

## v1.2.0 - 2025-06-01

### Added
- Comprehensive Edit Mode system with toggle
- Context menu for game management (rename/move/delete)
- Drag-and-drop support for games/images/manuals
- About dialog with version/license/contact info
- Updated in-app manual

### Improved
- File operation safety and error handling
- Resource management
- Process handling

## [v1.1.0] - 2025-05-22

### Control Scheme Changes
- **Revised playback controls** to better match original hardware behavior:
  - ⏹️ **Stop** now pauses playback
  - ▶️ **Play** handles resume
  - ⏏️ **Eject** terminates playback completely (replaces old Stop behavior)

### New Features
- ↪️ Added **Jump** functionality
- 🔄 Auto-scroll for game names exceeding 78 characters
- ⚡ Auto-pause during Fast Forward/Rewind operations

### UI Improvements
- Removed dedicated Pause/Resume button (streamlined into Stop/Play)
- Renamed "Set 000" to clearer "Counter Reset" label
- Updated all control descriptions and tooltips

### Technical Improvements
- Namespace standardized to `Acorn_Game_Loader`
- `UEFPLAY.PY` timing precision improved (0x0116 exact values fix cumulative drift)
