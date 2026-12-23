Imports System.Drawing
Imports System.Windows.Forms

' The Help window: a list of topics on the left, the chosen page on the right and a
' search box above. Every page is written below, so no Instructions.txt is needed.
'
' Page markup, one rule per line:
'   # Heading        ## Smaller heading
'   - Bullet point   > Tip, shown in a shaded box
'   **word** makes a word bold anywhere in a line.
Public Class HelpForm
    Inherits Form

    Private Class HelpTopic
        Public Title As String
        Public Body As String
        Public Plain As String

        Public Sub New(topicTitle As String, pageText As String)
            Title = topicTitle
            Body = pageText.Replace(vbCr, "").Trim(ControlChars.Lf)
            Plain = (topicTitle & " " & Body).Replace("**", "")
        End Sub

        Public Overrides Function ToString() As String
            Return Title
        End Function
    End Class

    Private ReadOnly _topics As New List(Of HelpTopic)
    Private ReadOnly _topicList As New ListBox()
    Private ReadOnly _page As New RichTextBox()
    Private ReadOnly _searchBox As New TextBox()
    Private ReadOnly _matchLabel As New Label()

    Private ReadOnly _bodyFont As New Font("Segoe UI", 10)
    Private ReadOnly _boldFont As New Font("Segoe UI", 10, FontStyle.Bold)
    Private ReadOnly _headingFont As New Font("Segoe UI", 16, FontStyle.Bold)
    Private ReadOnly _subheadingFont As New Font("Segoe UI", 11.5F, FontStyle.Bold)
    Private ReadOnly _headingColour As Color = Color.FromArgb(30, 60, 120)
    Private ReadOnly _tipBack As Color = Color.FromArgb(255, 248, 220)

    Public Sub New(Optional startTopic As String = Nothing)
        Me.Text = "Acorn Game Loader Help"
        Try
            Me.Icon = Form1.Icon
        Catch ex As Exception
            Debug.WriteLine($"No icon for Help: {ex.Message}")
        End Try
        Me.Size = New Size(980, 700)
        Me.MinimumSize = New Size(640, 420)
        Me.StartPosition = FormStartPosition.CenterParent
        Me.Font = New Font("Segoe UI", 9.5F)
        Me.BackColor = Color.White
        Me.KeyPreview = True

        AddTopics()

        ' Search across every page
        Dim searchPanel As New Panel() With {.Dock = DockStyle.Top, .Height = 40, .Padding = New Padding(10, 8, 10, 4)}
        _searchBox.PlaceholderText = "Search help (for example: CHAIN, Electron, manual, genre)"
        _searchBox.Dock = DockStyle.Fill
        _matchLabel.Dock = DockStyle.Right
        _matchLabel.Width = 170
        _matchLabel.TextAlign = ContentAlignment.MiddleRight
        _matchLabel.ForeColor = Color.DimGray
        searchPanel.Controls.Add(_searchBox)
        searchPanel.Controls.Add(_matchLabel)
        AddHandler _searchBox.TextChanged, Sub(s, args) FilterTopics()

        ' Topics on the left, the page on the right
        Dim split As New SplitContainer() With {.Dock = DockStyle.Fill, .FixedPanel = FixedPanel.Panel1, .SplitterWidth = 6}
        _topicList.Dock = DockStyle.Fill
        _topicList.BorderStyle = BorderStyle.None
        _topicList.Font = New Font("Segoe UI", 10.5F)
        _topicList.IntegralHeight = False
        _topicList.BackColor = Color.FromArgb(244, 246, 250)
        _topicList.ItemHeight = 26
        _topicList.DrawMode = DrawMode.OwnerDrawFixed
        AddHandler _topicList.DrawItem, AddressOf DrawTopic
        AddHandler _topicList.SelectedIndexChanged, Sub(s, args) ShowSelectedTopic()
        split.Panel1.Controls.Add(_topicList)
        split.Panel1.Padding = New Padding(10, 4, 0, 0)

        _page.Dock = DockStyle.Fill
        _page.ReadOnly = True
        _page.BackColor = Color.White
        _page.BorderStyle = BorderStyle.None
        _page.ScrollBars = RichTextBoxScrollBars.Vertical
        _page.DetectUrls = False
        _page.ShortcutsEnabled = True
        split.Panel2.Controls.Add(_page)
        split.Panel2.Padding = New Padding(16, 4, 10, 0)

        ' Close button
        Dim bottomPanel As New Panel() With {.Dock = DockStyle.Bottom, .Height = 48, .Padding = New Padding(10, 8, 10, 8)}
        Dim closeButton As New Button() With {.Text = "Close", .DialogResult = DialogResult.OK, .Dock = DockStyle.Right, .Width = 100}
        bottomPanel.Controls.Add(closeButton)

        Me.Controls.Add(split)
        Me.Controls.Add(searchPanel)
        Me.Controls.Add(bottomPanel)
        Me.AcceptButton = closeButton
        Me.CancelButton = closeButton

        AddHandler Me.Load, Sub(s, args)
                                split.SplitterDistance = 250
                                FilterTopics()
                                Dim first As HelpTopic = _topics.FirstOrDefault(Function(t) startTopic IsNot Nothing AndAlso
                                                                                     t.Title.Equals(startTopic, StringComparison.OrdinalIgnoreCase))
                                If first IsNot Nothing Then _topicList.SelectedItem = first
                                _topicList.Focus()
                            End Sub
        AddHandler Me.KeyDown, Sub(s, args)
                                   If args.Control AndAlso args.KeyCode = Keys.F Then
                                       _searchBox.Focus()
                                       _searchBox.SelectAll()
                                       args.SuppressKeyPress = True
                                   End If
                               End Sub
    End Sub

    ' --- Topic list and search ---------------------------------------------

    Private Sub FilterTopics()
        Dim term As String = _searchBox.Text.Trim()
        Dim keep As Object = _topicList.SelectedItem
        _topicList.BeginUpdate()
        _topicList.Items.Clear()
        For Each topic In _topics
            If term = "" OrElse topic.Plain.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0 Then _topicList.Items.Add(topic)
        Next
        _topicList.EndUpdate()

        If term = "" Then
            _matchLabel.Text = ""
        Else
            _matchLabel.Text = If(_topicList.Items.Count = 1, "1 page found", $"{_topicList.Items.Count} pages found")
        End If

        If _topicList.Items.Count = 0 Then
            _page.Clear()
            AddRun("Nothing in Help matches """ & term & """. Try a shorter word.", _bodyFont, Color.DimGray)
        ElseIf keep IsNot Nothing AndAlso _topicList.Items.Contains(keep) Then
            _topicList.SelectedItem = keep
            ShowSelectedTopic()
        Else
            _topicList.SelectedIndex = 0
        End If
    End Sub

    Private Sub DrawTopic(sender As Object, e As DrawItemEventArgs)
        If e.Index < 0 Then Return
        Dim picked As Boolean = (e.State And DrawItemState.Selected) = DrawItemState.Selected
        Using back As New SolidBrush(If(picked, _headingColour, _topicList.BackColor))
            e.Graphics.FillRectangle(back, e.Bounds)
        End Using
        Dim box As New Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height)
        TextRenderer.DrawText(e.Graphics, _topicList.Items(e.Index).ToString(), _topicList.Font, box,
                              If(picked, Color.White, Color.FromArgb(30, 30, 30)),
                              TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix)
    End Sub

    Private Sub ShowSelectedTopic()
        Dim topic = TryCast(_topicList.SelectedItem, HelpTopic)
        If topic Is Nothing Then Return
        RenderPage(topic)
        HighlightSearch()
    End Sub

    Private Sub HighlightSearch()
        Dim term As String = _searchBox.Text.Trim()
        Dim firstHit As Integer = -1
        If term <> "" Then
            Dim at As Integer = _page.Find(term, 0, RichTextBoxFinds.None)
            While at >= 0
                If firstHit < 0 Then firstHit = at
                _page.Select(at, term.Length)
                _page.SelectionBackColor = Color.FromArgb(255, 230, 120)
                If at + term.Length >= _page.TextLength Then Exit While
                at = _page.Find(term, at + term.Length, RichTextBoxFinds.None)
            End While
        End If
        _page.SelectionStart = If(firstHit >= 0, firstHit, 0)
        _page.SelectionLength = 0
        _page.ScrollToCaret()
    End Sub

    ' --- Drawing a page ------------------------------------------------------

    Private Sub RenderPage(topic As HelpTopic)
        _page.SuspendLayout()
        _page.Clear()
        For Each rawLine In topic.Body.Split(ControlChars.Lf)
            Dim lineText As String = rawLine.TrimEnd()
            If lineText.StartsWith("## ") Then
                AddRun(Environment.NewLine, _bodyFont, Color.Black)
                AddRun(lineText.Substring(3) & Environment.NewLine, _subheadingFont, _headingColour)
            ElseIf lineText.StartsWith("# ") Then
                AddRun(lineText.Substring(2) & Environment.NewLine, _headingFont, _headingColour)
            ElseIf lineText.StartsWith("- ") Then
                StartParagraph(bullet:=True)
                AddInline(lineText.Substring(2), Color.Black)
                AddRun(Environment.NewLine, _bodyFont, Color.Black)
                EndParagraph()
            ElseIf lineText.StartsWith("> ") Then
                StartParagraph(bullet:=False, indent:=12)
                Dim before As Integer = _page.TextLength
                AddRun("Tip:  ", _boldFont, Color.FromArgb(150, 90, 0))
                AddInline(lineText.Substring(2), Color.FromArgb(60, 45, 0))
                _page.Select(before, _page.TextLength - before)
                _page.SelectionBackColor = _tipBack
                _page.Select(_page.TextLength, 0)
                AddRun(Environment.NewLine, _bodyFont, Color.Black)
                EndParagraph()
            Else
                AddInline(lineText, Color.Black)
                AddRun(Environment.NewLine, _bodyFont, Color.Black)
            End If
        Next
        _page.ResumeLayout()
    End Sub

    Private Sub StartParagraph(bullet As Boolean, Optional indent As Integer = 0)
        _page.Select(_page.TextLength, 0)
        _page.SelectionBullet = bullet
        _page.BulletIndent = 14
        _page.SelectionIndent = If(bullet, 10, indent)
    End Sub

    Private Sub EndParagraph()
        _page.Select(_page.TextLength, 0)
        _page.SelectionBullet = False
        _page.SelectionIndent = 0
    End Sub

    ' Plain text with **bold** words
    Private Sub AddInline(lineText As String, colour As Color)
        Dim parts As String() = lineText.Split({"**"}, StringSplitOptions.None)
        For index As Integer = 0 To parts.Length - 1
            If parts(index) = "" Then Continue For
            AddRun(parts(index), If(index Mod 2 = 1, _boldFont, _bodyFont), colour)
        Next
    End Sub

    Private Sub AddRun(runText As String, runFont As Font, colour As Color)
        _page.Select(_page.TextLength, 0)
        _page.SelectionFont = runFont
        _page.SelectionColor = colour
        _page.SelectionBackColor = Color.White
        _page.SelectedText = runText
    End Sub

    ' --- The pages -------------------------------------------------------------

    Private Sub AddTopics()
        _topics.Add(New HelpTopic("Quick Start", "
# Quick Start
Acorn Game Loader plays your Acorn Atom, Acorn Electron, BBC Model B and BBC Master tape games from the PC's sound output into the real machine, just like a cassette player would.

## First time
- Connect the PC's headphone or line output to your machine's cassette socket (see **Connecting Your Acorn**).
- Choose your machine from the **System** menu: Acorn Atom, Acorn Electron, BBC Model B or BBC Master.
- Put your .uef files in that system's **Games** folder, or switch Edit Mode on and drag them onto the game list. Atom games can also be .atm files, or Atom files with no extension. A whole folder can be copied in with **Edit Mode → Import Games From Folder…**.
- Optionally switch Edit Mode on and use **Download Game Info** to add years, publishers, genres and descriptions (Electron, Model B and Master).

## Loading a game
- Click a game in the list.
- On the machine, type **CHAIN""""** and press **RETURN**. On a BBC Master, or a Model B with a disc system, type ***TAPE** and press **RETURN** first.
- On an Atom, type the command shown under the tape controls, press **RETURN**, then press **SPACE** when it says PLAY TAPE. With fast load on (the usual), that's ***RUN""NAME""** for every game. See **Acorn Atom**.
- Click **Play** in the app.
- Wait. Most games start by themselves when loading finishes.

> Turn the PC's volume up high and switch off any sound enhancements or equaliser. Most loading problems are a volume issue.
"))

        _topics.Add(New HelpTopic("Connecting Your Acorn", "
# Connecting Your Acorn
The app makes the same sound a cassette makes, so you need a lead from the PC's sound output to the machine's cassette socket.

## The cassette socket
- The Acorn Atom, BBC Model B, BBC Master and Acorn Electron all have a round 7-pin DIN cassette socket. On the Electron it is on the left-hand side; on the others it is at the back.
- Use a cassette lead with a 3.5 mm jack for the PC end, or an adaptor made for Acorn machines.
- The same lead works on all four. On the Atom, plug in only the jack that goes to the PC's headphone socket and leave any MIC or REMOTE plugs unplugged, because the Atom's other socket pins are live outputs. See **Acorn Atom → The lead**.

## Getting the level right
- Set the PC's volume high, usually 80 to 100 percent. The Atom usually needs it at full.
- Turn off sound enhancements, spatial sound and equalisers in Windows for that output.
- Use the headphone or line output, not Bluetooth.

## If the machine never hears the tape
- Try **Invert Signal** in the **System** menu. Some leads and adaptors turn the signal upside down, and the Atom and the others can each need it set differently. It starts on for the Atom and off for the others.
- On the Electron, Model B and Master, **Sine Wave Output** in the System menu can help a machine that loads unreliably.

## Game Saves need the other direction
- To save a game position to the PC, the machine's cassette output must reach the PC's microphone or line input. Many cassette leads have both plugs.
- On the Atom, only the input (pin 3) and 0 V (pin 2) match the BBC's socket. Before plugging in a BBC lead's MIC plug to record a save, check the lead's wiring against the Atom's cassette output pin.
"))

        _topics.Add(New HelpTopic("Acorn Atom", "
# Acorn Atom
The Atom loads at 300 baud, a quarter of the speed of the Electron and BBC, and uses its own tape format. Choose **Acorn Atom** from the **System** menu and the app plays Atom tapes the Atom's way.

## Games
- Atom games can be **.atm** files, Atom **.uef** files, or ATM files with **no extension**, as AtoMMC and many Atom collections keep them.
- Put them in the **Atom\Games** folder, or switch Edit Mode on and drag them onto the game list.
- A file with no extension is only listed if it really is an Atom program, so other files in the folder are left out.
- To copy in a whole folder of games, switch Edit Mode on and choose **Edit Mode → Import Games From Folder…**.

## The RAM column
- The game list has a **RAM** column for the Atom, showing the memory each game needs, written the archive's way: lower text space + graphics memory.
- **6K+6K** is an Atom with all its own RAM fitted (12K). **32K+6K** needs a memory expansion below #8000, and **6K+8K** the extra graphics memory up to #9FFF.
- The **RAM** box next to the view list shows only games that need a given amount.
- In Edit Mode it can be set with **Edit Details…** or the right-click **RAM** menu, for a game the app reads wrongly.

## Loading a game
- Click a game. The line under the tape controls shows the blocks, the load time and what to type on the Atom.
- **BASIC games** (most of them): type **LOAD""NAME""** and press **RETURN**. When it finishes, type **RUN**. LOAD sets TOP, the end of the program, which many games need, and starting them with *RUN instead leaves it wrong, so they stop with errors.
- **Machine-code games**: type ***RUN""NAME""** and press **RETURN**. The game starts by itself.
- When the Atom says **PLAY TAPE**, press **SPACE**, then click **Play** in the app.
- The name to type is the one stored in the file, which is often different from the file name. **LO.** is short for LOAD.
- ***LOAD""NAME"" address** loads a file somewhere other than its own address. Games don't need it, because every file loads to its own address unless told otherwise.
- ***CAT** followed by **SPACE** lists each block's name as it plays, which is a quick way to check the Atom hears the tape.

## The Atom Software Archive
- If the Atom Software Archive is anywhere inside your Atom games folder, the app lists its titles from the archive's own menu: proper names, publishers and genres, one entry per title, without the data and support files.
- The line under the tape controls shows exactly what to type for each title, taken from the archive. Some need **?18=#82** first, which moves BASIC's text space to #8200.
- Titles in more than one part go on one tape, in order. With fast load, most come in all in one go (see below). At normal speed, the tape stops by itself before each part and the line says what to type next. Type it, press **RETURN** and **SPACE**, then click **Play**.
- Choose **Runs on a 12K Atom** in the view list to hide titles that need more memory, extra ROMs (such as the floating point ROM), an AtoMMC joystick or other hardware. The info box shows what each title needs.
- A title's README, when the archive has one, is shown in the info box.
- Archive titles can't be renamed, moved or deleted here, but they can have pictures, info, manuals and favourites like any other game.
- Games you add yourself, outside the archive's folder, are listed as usual.
- Pictures for archive titles go in the **Atom\Images** folder, named as the game is listed, such as Cylon Attack.png. A screenshot pack named this way can simply be copied in.
- Fast load also works for most titles in parts: the loader takes every part in one go, so there is nothing to type in between. Titles whose parts need typing in between, or a load address, play at normal speed, and the line under the picture says so.

## The lead
- The Atom has the same 7-pin DIN cassette socket as the BBC: pin 3 is the input to the Atom and pin 2 is 0V, so a BBC or Electron cassette lead works.
- Use only the plug that goes to the PC's headphone socket. Leave any MIC or REMOTE plugs unplugged, because the Atom's other pins are live outputs.

## Fast Load
- **Atom Fast Load** in the **System** menu loads games many times faster: **Fast**, **Turbo** or **Ultra**, or **Off** for normal speed. It starts on **Ultra**.
- A game can have its own speed. In Edit Mode, pick it from the **Load:** box between Tape Control and Tape Counter, or right-click games and choose **Fast Load**. **Default** uses the System menu's speed. Use this for the odd game that only loads on Turbo, or not at all fast.
- With fast load on, every game is loaded with ***RUN""NAME""**, BASIC games too, as the line under the tape controls shows. A small loader comes first at normal speed, then the game arrives at the chosen speed and starts by itself. For BASIC games the loader sets TOP first, just as LOAD would.
- The line under the tape controls shows the new load time. Cylon Attack takes about 4 minutes normally and under 30 seconds on Turbo.
- A character in the top right corner of the screen changes as each block arrives.
- If a block fails, the Atom simply waits for it. Press **Rewind**, then **Play**, and it carries on.
- If Ultra doesn't load on your Atom, try Turbo, then Fast.
- Fast load works with .atm files and Atom files with no extension. Atom .uef files, and the rare game that fills the memory the loader uses, play at normal speed, and the line under the tape controls says so.

## Signal and volume
- The Atom plays with **Invert Signal** on (in the **System** menu), which suits a standard Acorn lead. If the Atom never sees the tape, try switching it off.
- Turn the PC's volume up to full and switch off sound enhancements.

## Game saves
- Games that save to tape can be recorded as on the other machines: see **Game Saves**. When the Atom says **RECORD TAPE**, click **Save** in the app first, then press **SPACE** on the Atom.
- Recording needs the Atom's cassette output wired to the PC's input. Check the lead first, as only pins 2 and 3 are wired the same as on the BBC.

## Errors
- **SUM ERROR 6**: a block arrived but didn't add up, and the Atom stops loading. Press **Eject**, check the volume, type the command again and press **Play**.
- **REWIND TAPE**: the Atom missed a block and waits. Press **Rewind** in the app, press **SPACE** on the Atom, then **Play**.
- **ERROR** with a number while a BASIC game runs, straight after loading: it was probably started with *RUN at normal speed. Load it with **LOAD**, then type **RUN**, or switch fast load on.
- A game that needs more memory or a ROM you don't have may crash or show errors. Check its **RAM** column and the info box, or choose **Runs on a 12K Atom** in the view list.

> Download Game Info has no Atom source yet. Use **Edit Details** to add a game's year, publisher and genre, and drag a picture onto the picture box.
"))

        _topics.Add(New HelpTopic("Systems", "
# Systems
The **System** menu switches between the Acorn Atom, Acorn Electron, BBC Model B and BBC Master. Each has its own games, pictures, manuals, info, favourites and settings.

## Folders
- Each system has a folder inside the app folder: **Atom**, **Electron**, **ModelB** and **Master**.
- Inside each are **Games**, **Images**, **Manuals**, **Info** and **Settings**.
- You can point any of these at a folder of your own in **Settings** for that system.

## Games that run on more than one machine
- Many Model B games also run on the Master, and some BBC games run on the Electron. Put a copy in each system's Games folder you want it to show in, or point both systems' Games folder at the same place in Settings.

## Coming from an earlier version
- The first time this version starts, it asks which machine your existing games are for. They stay where they are; that system is simply set to use those folders.
- The old settings file is kept as settings_v1.2.txt in the app folder.

## Invert Signal
- **Invert Signal** at the bottom of the **System** menu turns the tape signal upside down for the current system. It's on for the Atom and off for the others. Try changing it if a machine never finds the tape.

## Sine Wave Output
- **Sine Wave Output** (Electron, Model B and Master) plays the tape as a smooth sine wave instead of a square one. Try it if a machine loads unreliably. The Atom always plays a sine wave.

## Short Leader (Test)
- **Short Leader (Test)** plays only 50% or 25% of each lead tone, so tapes start sooner. The short tones between blocks are kept. It's for testing: if loading becomes unreliable, go back to **100%**.
- Each system keeps its own Invert Signal, Sine Wave and Short Leader settings.
"))

        _topics.Add(New HelpTopic("The Game List", "
# The Game List
The list shows every game in the current system's Games folder, including subfolders: .uef files, and on the Atom .atm files, Atom files with no extension and the titles of the Atom Software Archive.

## Columns
- **Title**: the game's name. File names are tidied for display: underscores become spaces and words are capitalised, so chuckie_egg shows as Chuckie Egg. The file itself isn't renamed. Atom Software Archive titles show the archive's own names.
- **Year**, **Publisher** and **Genre**: from the game's info, once downloaded or typed in. A year and publisher in the file name, such as Repton (1985)(Superior), are used when there's no info. For Atom Software Archive titles, the publisher and genre come from the archive.
- **RAM** (Atom only): the memory a game needs, written as the Atom Software Archive writes it: lower text space + graphics memory. **6K+6K** is an Atom with all its own RAM (12K). **32K** needs a memory expansion below #8000, and **8K** the extra graphics memory up to #9FFF. It comes from the archive's menu, or from where the game's files load. In Edit Mode you can set it with **Edit Details…** or the right-click **RAM** menu.

## Finding games
- Type in the **search box** to show only games whose title, year, publisher or genre matches. Several words must all match.
- The **view dropdown** beside it shows All Games, Favourites, or one genre from the list under **Genres**. With the Atom Software Archive it also has **Runs on a 12K Atom**.
- On the Atom, the **RAM dropdown** shows only games that need that much memory.
- The window title shows how many games are listed out of the total.

## Favourites
- Right-click a game and choose **Add to Favourites**. Favourites have a ★ in front.
- This works whether Edit Mode is on or off.
"))

        _topics.Add(New HelpTopic("Playing a Tape", "
# Playing a Tape
The tape controls work like a cassette deck.

## Before you press Play
- The line under the tape controls shows how many blocks the tape has and roughly how long it takes to load. On the Atom it also shows what to type, and whether fast load is used.

## While it plays
- The bar between Tape Control and Tape Counter fills as the tape plays, and the line underneath shows how far through it is and roughly how long is left.

## Buttons
- **Play**: starts the selected game. If the tape is stopped, Play carries on from where it stopped.
- **Stop**: pauses the tape.
- **Rewind**: goes back one block and pauses. Click **Play** to carry on. Use this after a loading error, such as Data? or Block? on the BBC and Electron, or REWIND TAPE on the Atom.
- **Forward**: skips to the next block and pauses.
- **Eject**: stops the tape completely so you can choose another game.

## Tape Counter
- **Current Block** shows where the tape is, out of the total.
- **Counter Reset** marks the current block, like zeroing a tape counter.
- **Jump** goes back to the marked block, which is useful for games that load each level from tape.

> The game list is locked while a tape is playing. Press **Eject** to choose another game.
"))

        _topics.Add(New HelpTopic("Game Saves", "
# Game Saves
Some games can save your position to tape. The app can record that save to the PC and play it back later.

## Saving
- In the game, choose its save option. It will ask you to press RECORD and then RETURN, or something similar. The Atom says RECORD TAPE and waits for **SPACE**.
- Click **Save** in the Game Saves box. The button changes to Stop.
- Wait for Waiting for signal, then press **RETURN** on the machine (**SPACE** on the Atom).
- When the machine has finished saving, click **Stop**.

## Loading
- In the game, choose its load option.
- Click **Load** in the Game Saves box and pick the save you want.
- The save plays into the machine.

> Saves are kept in the Saves folder in the app folder, one folder per game. Recording needs the machine's cassette output connected to the PC's input.
"))

        _topics.Add(New HelpTopic("Game Info", "
# Game Info and Pictures
## Downloading
- Switch Edit Mode on, then choose **Edit Mode → Download Game Info and Pictures**.
- It makes info for games that have none, and fills in an empty year, publisher, developer, genre or players line in info you already have. Details that already have something in them are never changed.
- On the BBC Model B and Master it also finds a picture for games that have none.
- To fetch info for just some games, select them, right-click and choose **Download Game Info**.
- There's no online source for the Atom yet. Atom Software Archive titles already have a publisher and genre from the archive. Type anything else with **Edit Details…**, and add pictures by dragging them in or copying them into the **Atom\Images** folder.
- Downloads run in the background, so you can keep using the app. Pictures you already have are never replaced.
- Games that aren't found are tried again each time you download, so you can run it again whenever you like.

## Where it comes from
- **Complete BBC Micro Games Archive** (bbcmicro.co.uk), for the Model B and Master: year, publisher, author, genre, players, joystick, save, which BBC models it runs on, notes, and a screenshot. Only the game's page and screenshot are read, never the game files.
- For the Electron, only the genre, author and players are taken from that archive, from the BBC version of the game. The year and publisher of an Electron release can differ, so those come from Wikipedia.
- **Wikipedia**: a description where the game has its own article, and the details for Electron games. Only articles Wikipedia lists as BBC Micro and Acorn Electron games are used.
- **Wikipedia's List of Acorn Electron games**: a year and publisher for many games that have no article.

## The info box
- Details such as Title, Year and Publisher are at the top, one per line. The description is below, split into paragraphs, and where it came from is at the bottom.
- The first line is left empty so the **Manual** button doesn't cover anything.
- In Edit Mode you can type straight into the info box. Changes are saved when you click away or choose another game.

## Info from an earlier version
- Earlier versions showed a game's .txt file from the **Manuals** folder in the info box. Now game info lives in the **Info** folder, and the Manuals folder is for manuals only.
- Use **Edit Mode → Move Info From Manuals Folder…** once to move them across. Untick any that are real manuals; larger files start unticked.
- A copy of each file moved is kept in Manuals\Moved to Info. Then run **Download Game Info and Pictures** to fill in what's missing.

## Pictures
- In Edit Mode, drag a picture onto the picture area to add or replace one.
- The picture can come from your PC or straight from a web page: drag the picture from the browser onto the picture area. It is saved under the game's name, like a dropped file. PNG, JPEG, GIF and BMP pictures work; for a WebP picture, save it from the browser as PNG or JPEG first.
- Electron and Atom pictures aren't downloaded yet, so add those by dragging them in.
"))

        _topics.Add(New HelpTopic("Manuals", "
# Manuals
## Viewing
- The **Manual** button sits at the top right of the info box. It is greyed out when the game has no manual.
- Text manuals and pictures open in a window inside the app.
- PDF and web-page manuals open in an app window if Microsoft Edge WebView2 is available. Otherwise they open in Windows' default viewer.

## Adding manuals
- Switch Edit Mode on, right-click a game and choose **Add Manual…**.
- Or drag a manual file onto the info box in Edit Mode.
- PDF, text, web pages and pictures are all accepted.

## Naming
- A manual is matched to a game by file name: the same name as the game file, for example Elite.pdf for Elite.uef.
- Extra manuals can add a note in brackets, such as Elite (Flight Manual).pdf. When there are several, the button shows Manuals and lets you pick one.

> Manuals from an earlier version, which were shown in the info box, still work: they open from the Manual button now.
"))

        _topics.Add(New HelpTopic("Edit Mode", "
# Edit Mode
Edit Mode protects your collection from accidental changes. Switch it on in **Edit Mode → Editor Off** (it changes to Editor On).

## What Edit Mode unlocks
- **Download Game Info and Pictures** and **Move Info From Manuals Folder…** in the Edit Mode menu.
- **Import Games From Folder…**: copies every game in a folder, and its subfolders, into this system's games folder. Files already there are left alone, and the window stays usable while it copies.
- **Import Manuals From Folder…**: copies manuals to the games they belong to, matched by title (The, underscores, machine names and II/2 don't matter). Notes in brackets are kept, such as Elite (Flight Manual).pdf. A manual that fits more than one game is left for you to add with Add Manual.
- On the Atom, the **Load:** box by the tape controls sets the picked game's fast load speed.
- Typing in the info box.
- Dragging files in: game files onto the list (.uef, and on the Atom .atm or Atom files with no extension), pictures onto the picture (from your PC or a web page), and manuals onto the info box.
- Selecting several games with **Shift**-click or **Ctrl**-click.

## Right-click menu
- **Add to Favourites** / **Remove from Favourites**.
- **Edit Details…**: change the title shown, year, publisher, developer and genre in one window.
- **Genre**: pick a genre, No Genre, or **New Genre…** to create your own. Several genres can be separated with commas.
- **RAM** (Atom): the memory the games need, or **As Found in the Files**.
- **Fast Load** (Atom): the games' own fast load speed, or **Default** for the System menu's.
- **Download Game Info** (Electron, Model B and Master): info, and on the BBC systems pictures, for just the picked games.
- **Rename**: renames the game file, and its picture, info and manuals with it.
- **Add Manual…**: attach a manual file.
- **Move**: move games to another folder.
- **Delete**: moves games and their pictures, info and manuals to the Recycle Bin, after asking first.
When several games are selected, the menu acts on all of them and says how many.
"))

        _topics.Add(New HelpTopic("Settings", "
# Settings
Open **Settings** from the menu bar. The settings are for the current system; the window title shows which one.

## Folders
- **Games**, **Images**, **Manuals** and **Info**: leave a box blank to use the system's own folder inside the app folder, or click **Browse** to choose your own.
- **Remember last game**: selects the game you last used for that system when it opens.
"))

        _topics.Add(New HelpTopic("Files and Folders", "
# Files and Folders
## Inside each system folder (Atom, Electron, ModelB, Master)
- **Games**: your game files: .uef, and for the Atom also .atm files, Atom files with no extension and the Atom Software Archive. Subfolders are fine.
- **Images**: one picture per game, named the same as the game file, such as Elite.png.
- **Manuals**: manual files, named the same as the game file.
- **Info**: one text file per game holding its details and description.
- **Settings**: that system's settings, favourites, title changes and download notes, its tape options (Invert Signal, Sine Wave, Short Leader and the Atom's fast load speed) and each Atom game's own fast load speed.

## In the app folder
- **Saves**: your game saves, one folder per game.
- **agl.txt**: which system was open last.

> Back up the Settings and Info folders now and then. They hold everything you've edited by hand.
"))

        _topics.Add(New HelpTopic("Troubleshooting", "
# Troubleshooting
## The machine never finds the game
- Turn the volume up and switch off sound enhancements.
- On a BBC Master, or a Model B with a disc system, type ***TAPE** and press **RETURN** before CHAIN"""".
- Check the lead is in the headphone or line output and fully in the cassette socket.
- Try switching **Invert Signal** in the **System** menu.
- On the Atom, type the command first, press **SPACE** at PLAY TAPE, and only then click **Play**. ***CAT** then **SPACE** lists the names it hears, to check the Atom hears the tape at all.

## Data? or Block? errors (SUM ERROR or REWIND TAPE on the Atom)
- Press **Rewind**, then **Play**. The machine reads the block again. See **Acorn Atom → Errors** for the Atom.
- If it happens at the same place every time, try a slightly lower volume if it is at 100 percent.

## A game loads but won't run
- Some games only run on one machine. A Model B game may not run on an Electron, and a few older Model B games don't run on a Master.
- On the Atom, check the **RAM** column and the info box: the game may need more memory, a ROM such as the floating point ROM, or other hardware.
- If an Atom game only fails with fast load, give it a slower speed, or Off, with the **Load:** box in Edit Mode.

## No info found
- Downloads need Edit Mode on and an internet connection.
- Some games are known on Wikipedia by a different name. Try renaming the game, or type the details in with **Edit Details…**.
- There's no download source for Atom games yet.

## The Manual button is greyed out
- No manual is matched to this game yet. Use **Add Manual…** in Edit Mode.
"))

        _topics.Add(New HelpTopic("Acorn Keys", "
# Acorn Keys Quick Reference
## Acorn Atom
- **LOAD""NAME""** then **RETURN**: load a BASIC program; type **RUN** when it finishes. **LO.** is short for LOAD.
- ***RUN""NAME""** then **RETURN**: load and run a machine-code program, and every game when fast load is on.
- ***LOAD""NAME""** then **RETURN**: load a file without running it, as some titles in parts need.
- ***CAT** then **SPACE**: list the names of the files as the tape plays.
- **SPACE**: answer PLAY TAPE and RECORD TAPE.
- **ESC**: stop loading, or stop a BASIC program.
- **BREAK**: reset the Atom. A BASIC program in memory can usually be got back with **OLD**.

## BBC Model B and BBC Master
- ***TAPE** then **RETURN**: switch to the cassette filing system. Needed on a Master, and on a Model B with a disc system.
- **CHAIN""""** then **RETURN**: load and run the next program on the tape.
- ***RUN** then **RETURN**: load and run a machine-code program, when a game's instructions say so.
- **ESCAPE**: stop loading, or stop a BASIC program.
- **BREAK**: reset the machine. SHIFT + BREAK boots from disc, not tape.

## Acorn Electron
- **CHAIN""""** then **RETURN**: load and run the next program on the tape.
- **ESCAPE**: stop loading.
- **BREAK**: reset the machine.
- With a Plus 3 disc interface fitted, type ***TAPE** and press **RETURN** first.
"))
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        If disposing Then
            _bodyFont.Dispose()
            _boldFont.Dispose()
            _headingFont.Dispose()
            _subheadingFont.Dispose()
        End If
        MyBase.Dispose(disposing)
    End Sub
End Class
