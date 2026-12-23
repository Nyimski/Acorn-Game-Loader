# Acorn Game Loader
A comprehensive GUI application for loading Acorn Atom, Acorn Electron, BBC Model B and BBC Master games onto original hardware from your PC's sound output, with fast loading on the Atom, tape control and automatic game info and pictures.

[Download AGL v1.5.0](https://github.com/Nyimski/Acorn-Game-Loader/releases/tag/v1.5.0) &middot; [AGL Online](https://nyimski.net/AGL_Online.html) (the loader in your browser) &middot; [Games packs, assets and the Atom Software Archive](https://nyimski.net/Downloads.html)

## Screenshot

![AGL](https://nyimski.net/Images/AGL.png)


## Features

### Core Functionality
- **Four Systems**: Acorn Atom, Acorn Electron, BBC Model B and BBC Master, each with its own games, pictures, manuals, info and settings
- **Game Browser** with instant search (supports multi-term filtering across title, year, publisher, genre and RAM)
- **Columns**: Title, Year, Publisher and Genre, plus RAM on the Atom
- **Views**: All Games, Favourites or any genre, plus a RAM filter and **Runs on a 12K Atom** on the Atom
- **Picture Viewer** (PNG, JPEG, GIF and BMP)
- **Game Info Panel**: year, publisher, developer, genre, players and description, editable in Edit Mode
- **Manual Viewer**: PDF, TXT, web pages and pictures, inside the app
- Supports **.uef** game files, and on the Atom **.atm** files and the extension-less ATM files used by AtoMMC collections
- Reads the **Atom Software Archive** straight from its own menu: every title by name, with publisher, genre, what it needs and exactly what to type
- Subfolders inside the Games folder are fully supported

### Tape Control
- ▶️ **Play**: Start/Resume game playback
- ⏹️ **Stop**: Pause the tape
- ⏏️ **Eject**: Completely end playback
- ⏪ **Rewind**: Move back 1 tape block
- ⏩ **Forward**: Jump to next tape block
- 🔢 **Tape Counter** and progress bar: block number, percentage played and time left
- 0️⃣ **Counter Reset**: Mark reference point (e.g., after loading screens)
- ↪️ **Jump**: Jumps to the block set by Counter Reset
- ⏱️ **Load Time** and blocks shown for the current game before you press Play, and on the Atom the exact command to type
- ⏸️ **Tape stops between parts** for Atom titles in several parts at normal speed, with the next command to type

### Atom Fast Load
- ⚡ A small loader is sent at the Atom's normal 300 baud, then the game arrives many times faster and starts by itself: Cylon Attack takes about 4 minutes normally and well under 30 seconds on Ultra
- Four speeds: **Ultra** (default), **Turbo**, **Fast** and **Off**, chosen in the System menu, and per game in Edit Mode
- Titles in several parts load all in one go, with nothing to type in between
- BASIC games are started properly, with TOP set as `LOAD` and `RUN` would
- A bad block is simply waited for: **Rewind**, then **Play**
- Falls back to normal speed, and says why, for the few games that leave no room for the loader

### Game Saves
- 💾 **Save**: records a game's save from the machine's cassette output, waiting for the signal to start
- 📂 **Load**: plays a save back into the machine like a tape

### Game Info and Pictures
- 📝 **Download Game Info and Pictures**: year, publisher, developer, genre, players and description
- Sources: the **Complete BBC Micro Games Archive** (bbcmicro.co.uk, including screenshots for the Model B and Master) and **Wikipedia** (articles and the List of Acorn Electron games)
- Atom Software Archive titles get their publisher, genre and memory needs from the archive itself
- Only fills in what's missing: your own edits and pictures are never overwritten
- Runs in the background so you can keep using the app

### Edit Mode
- **Edit Details**: title, year, publisher, developer, genre and (Atom) RAM in one window
- **Genres**: pick, create your own, or use several per game
- **RAM** and **Fast Load** speed per game on the Atom
- **Download Game Info** for just the selected games
- **Rename**: renames the game and its picture, info and manuals together
- **Move** and **Delete** (sent to the Recycle Bin)
- **Add Manual**, **Import Manuals From Folder** and **Import Games From Folder**
- **Move Info From Manuals Folder** for info files from earlier versions
- Drag and drop games, pictures (from your PC or straight from a web page) and manuals into the app
- Multi-select with Shift-click and Ctrl-click

### Convenience Features
- ★ **Favourites**
- **Remember Last Game**: Auto-reopens your last-played game
- **Customizable Folders**: Set paths for games, images, manuals and info per system
- **Tape Options per system**: Invert Signal, Sine Wave Output (Electron and BBC) and Short Leader
- **Built-in Help** covering connecting, loading and every feature

## Requirements
- **Windows 10/11** (64-bit)
- **.NET 8.0 Desktop Runtime**
- **Python** (embedded in distribution)
- **Microsoft Edge WebView2** (optional, for viewing PDF and web-page manuals inside the app)
- An Acorn cassette lead with a 3.5 mm jack, or an adaptor made for Acorn machines

## Installation
1. Download the latest release
2. Extract to preferred location
3. Run `Acorn Game Loader.exe`
4. Choose your system from the **System** menu and add your games
5. Optional, from [nyimski.net](https://nyimski.net/Downloads.html):
   - the **Electron Games Pack** and **BBC Micro Games Pack**, and the **Electron**, **Model B + Master** and **Atom Assets** (screenshots and game info, to unzip into each machine's folder)
   - the **Atom Software Archive** (by David Banks): unzip it anywhere inside the `Atom\Games` folder
   - **Atom Pictures**: copy them into the `Atom\Images` folder

## Connecting Your Acorn
The Atom, Electron, BBC Model B and BBC Master all have a round 7-pin DIN cassette socket, so one ordinary Acorn cassette lead does for all four. Plug the 3.5 mm jack into the PC's headphone or line output, not Bluetooth.
- **Acorn Atom**: plug in only the jack that goes to the headphone socket and leave any MIC or REMOTE plugs out, as the Atom's other socket pins are live outputs
- **Game saves** need the other direction too: the machine's cassette output to the PC's microphone or line input

## Usage Guide

### First-Time Setup
1. Choose your machine from the **System** menu
2. Open **Settings** (Menu → Settings) and set folders if you don't want the standard ones inside the app folder:
   - Games
   - Images
   - Manuals
   - Info
3. Set the **Tape Options** in the System menu if needed (Invert Signal is on for the Atom and off for the others)
4. Enable "Remember Last Game" if desired

Coming from v1.2? The first time v1.5.0 starts it asks which machine your existing games are for, and keeps using those folders.

### Playing Games
1. Select game from list (use search to filter)
2. On the machine type:
   - **Electron / BBC Micro**: `CHAIN""` (or `*RUN` if the game needs it) and press **RETURN**. On a Master, or a BBC with a disc system, type `*TAPE` first
   - **Atom**: the command shown under the tape controls, usually `*RUN"NAME"` with fast load, press **RETURN**, then **SPACE** when it says PLAY TAPE
3. Click **Play** in the app
4. Most games start by themselves when loading finishes
5. Use **Stop**, **Rewind**, **Forward** as needed

### Edit Mode Features
1. Enable **Edit Mode** (Menu → Edit Mode → Editor On)
2. Select one or more games and right-click for options:
   - **Edit Details**, **Genre**, **RAM**, **Fast Load**
   - **Download Game Info**
   - **Rename**, **Move**, **Delete**
   - **Add Manual**
3. On the Atom, set the selected game's **Fast Load** speed in the **Load:** box by the tape controls
4. Drag and drop files directly onto:
   - Game list (to add games)
   - Image panel (to update pictures)
   - Info panel (to add manuals)

### Saving Progress
1. In-game, select or type the save command. It will say "Press Record Then Return" or similar (RECORD TAPE on the Atom)
2. Click **Save** in the Game Saves section (it changes to Stop) and wait for "Waiting for signal..."
3. Press **RETURN** on the machine (**SPACE** on the Atom) and wait for the save to finish
4. When the machine has finished saving, click **Stop**. Saves are kept in the `Saves` folder, one folder per game

### Loading Progress
1. In-game, select or type the load command
2. Click **Load** in Game Saves and choose the save
3. It plays into the machine like a tape

## Folder Layout
Each system has its own folder inside the app folder: `Atom`, `Electron`, `ModelB` and `Master`.
- **Games**: your game files (subfolders are fine; the Atom Software Archive can go anywhere in here)
- **Images**: one picture per game
- **Manuals**: manual files
- **Info**: one text file per game
- **Settings**: favourites, title changes, tape options and fast load choices for that system

The app folder also holds **Saves** (your game saves) and `agl.txt` (the system open last).

## File Naming Convention
All supporting files must match the game filename:
- Game: `GameName.uef` (or `.atm` on the Atom)
- Image: `GameName.png` (or .jpg, .gif, .bmp)
- Manual: `GameName.pdf` (or .txt, .html, .jpg etc.); extra manuals can add a note in brackets, e.g. `Elite (Flight Manual).pdf`
- Info: `GameName.txt`

Atom Software Archive titles use the name shown in the list, e.g. `Cylon Attack.png`.

## Technical Details
- Tape signal generated at 44.1kHz: square or sine wave for the Electron and BBC, sine wave for the Atom
- Atom tapes made in the Atom's own format (300 baud, CUTS), from ATM files or Atom UEFs
- Custom Atom fast loader, assembled for each game, that times the tape signal itself, so it works with the signal either way up
- Background scanning and downloading

## Troubleshooting
- **The machine never finds the game?** Check:
  - PC volume is high (80-100%, full for the Atom) with sound enhancements and equalisers off
  - The cable is in the headphone or line output, not Bluetooth
  - Try **Invert Signal** in the System menu, then **Sine Wave Output** (Electron and BBC)
  - On the Atom, type the command and press SPACE at PLAY TAPE before clicking Play
- **Data? or Block? (SUM ERROR or REWIND TAPE on the Atom)?** Press **Rewind** then **Play**
- **Atom game won't fast load, or errors after loading?** Give it a slower fast load speed, or Off, in Edit Mode; check its **RAM** column and info for memory or ROMs it needs
- **No info or pictures?** Check:
  - Edit Mode is enabled
  - Internet connection
  - Try renaming the game, or type the details with **Edit Details**
- **Edit Mode features not appearing?** Ensure:
  - Edit Mode is enabled (Menu → Edit Mode → Editor On)
  - You're right-clicking on a game in the list

## Acknowledgements
- The **Atom Software Archive** is by David Banks; AGL reads it but doesn't include it
- Game info from the **Complete BBC Micro Games Archive** (bbcmicro.co.uk) and **Wikipedia** (text under CC BY-SA 4.0)

## Contributing
This project welcomes contributions under GPLv3 license. Feel free to:
- Report issues or suggest features
- Submit pull requests
- Fork for your own modifications

## License
GNU General Public License v3.0 - See [LICENSE](LICENSE.txt) for details.
