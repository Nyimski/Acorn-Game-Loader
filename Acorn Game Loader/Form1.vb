Imports System.IO
Imports System.IO.Compression
Imports System.Diagnostics
Imports System.Drawing
Imports System.Text.RegularExpressions
Imports System.Threading.Tasks

Public Class Form1
    Public Const APP_VERSION As String = "1.5.0"

    ' ===== SYSTEMS =====
    ' Each machine has its own folder in the app folder, such as ModelB\Games,
    ' ModelB\Images, ModelB\Manuals, ModelB\Info and ModelB\Settings. A folder chosen
    ' in that system's Settings is used as it is instead.
    Private Shared ReadOnly _systemOrder As String() = {"Atom", "Electron", "ModelB", "Master"}
    Private Shared ReadOnly _systemNames As New Dictionary(Of String, String) From {
        {"Atom", "Acorn Atom"}, {"Electron", "Acorn Electron"}, {"ModelB", "BBC Model B"}, {"Master", "BBC Master"}}
    Private _currentSystem As String = "ModelB"
    Private Shared ReadOnly _appSettingsPath As String = Path.Combine(Application.StartupPath, "agl.txt")
    Private Const SYSTEM_PREFIX As String = "System="
    Private Const INFO_FOLDER_PREFIX As String = "InfoFolder="
    Private Const FAVOURITE_PREFIX As String = "Favourite="

    ' Folder paths for the current system
    Dim GameFolder As String = ""
    Dim ImageFolder As String = ""
    Dim ManualFolder As String = ""
    Dim InfoFolder As String = ""

    Private _lastSelectedGame As String = String.Empty
    Private _allGames As New List(Of String)()
    Private ReadOnly _gameFiles As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    ' Titles from the Atom Software Archive, when it is in the Atom games folder
    Private ReadOnly _archiveEntries As New Dictionary(Of String, AtomArchiveEntry)(StringComparer.OrdinalIgnoreCase)
    Private _archiveCache As List(Of AtomArchiveEntry) = Nothing
    Private _archiveCacheKey As String = ""
    Private _playingCommands As List(Of String) = Nothing
    Private _currentSearchTerm As String = ""
    Private _currentImagePath As String = ""
    Private _editModeEnabled As Boolean = False
    Private _editModeMenuItem As ToolStripMenuItem = Nothing
    Private _downloadMenuItem As ToolStripMenuItem = Nothing
    Private _moveInfoMenuItem As ToolStripMenuItem = Nothing

    ' Allowed file extensions
    Private ReadOnly _allowedImageExtensions As String() = {".png", ".jpg", ".jpeg", ".gif", ".bmp"}
    Private Shared ReadOnly _allowedManualExtensions As String() = {".txt", ".pdf", ".htm", ".html", ".png", ".jpg", ".jpeg", ".gif", ".bmp"}
    Private Shared ReadOnly _pictureManualExtensions As String() = {".png", ".jpg", ".jpeg", ".gif", ".bmp"}
    Private Shared ReadOnly _webManualExtensions As String() = {".pdf", ".htm", ".html"}

    ' Process and playback control
    Private uefPlayProcess As Process = Nothing
    Private _childProcesses As New List(Of Process)()
    Private controlFilePath As String = Path.Combine(Path.GetTempPath(), "uef_control.txt")
    Private totalBlocksFilePath As String = Path.Combine(Path.GetTempPath(), "total_blocks.txt")
    Private nextBlockFilePath As String = Path.Combine(Path.GetTempPath(), "next_block.txt")
    Private saveStatusFile As String = Path.Combine(Path.GetTempPath(), "save_status.txt")
    Private saveControlFile As String = Path.Combine(Path.GetTempPath(), "save_control.txt")

    ' File system watcher
    Private WithEvents _gameFolderWatcher As FileSystemWatcher

    ' Counters and timers
    Private tapeCounter As Integer = 0
    Private totalBlocks As Integer = 0
    Private zeroedBlock As Integer = 0
    Private tapeCounterTimer As New Timer() With {.Interval = 1000}
    Private WithEvents TimerSaveStatus As New Timer() With {.Interval = 500}
    Private WithEvents TimerResetStatus As New Timer() With {.Interval = 10000, .Enabled = False}
    Private isRecording As Boolean = False
    Private isStopped As Boolean = False

    ' Scrolling text variables
    Private WithEvents scrollTimer As New Timer() With {.Interval = 100} ' Lower = faster scrolling
    Private scrollText As String = ""
    Private scrollIndex As Integer = 0
    Private Const DISPLAY_CHARS As Integer = 78

    ' Added in code: tape details under the tape controls, and download progress
    Private _tapeInfoLabel As Label = Nothing
    Private _statusLabel As Label = Nothing
    Private _manualButton As Button = Nothing
    Private ReadOnly _currentManuals As New List(Of String)

    ' ===== FOLDERS AND SETTINGS =====

    Private Shared Function SystemRoot(systemKey As String) As String
        Return Path.Combine(Application.StartupPath, systemKey)
    End Function

    Private Shared Function SystemSettingsFolder(systemKey As String) As String
        Return Path.Combine(SystemRoot(systemKey), "Settings")
    End Function

    Private ReadOnly Property SettingsFilePath As String
        Get
            Return Path.Combine(SystemSettingsFolder(_currentSystem), "settings.txt")
        End Get
    End Property

    Private Shared Function ResolveFolder(folder As String) As String
        Return If(Path.IsPathRooted(folder), folder, Path.Combine(Application.StartupPath, folder))
    End Function

    ' settings.txt lines: 0 games, 1 images, 2 manuals, 3 remember last game, 4 last game,
    ' then InfoFolder=, Favourite= lines and anything else, which is kept
    Private Function ReadSettingsLines() As List(Of String)
        Dim lines As New List(Of String)
        Try
            If File.Exists(SettingsFilePath) Then lines.AddRange(File.ReadAllLines(SettingsFilePath))
        Catch ex As IOException
            Debug.WriteLine($"Could not read {SettingsFilePath}: {ex.Message}")
        End Try
        While lines.Count < 5
            lines.Add(If(lines.Count = 3, "True", ""))
        End While
        Return lines
    End Function

    Private Sub WriteSettingsLines(lines As List(Of String))
        Try
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFilePath))
            File.WriteAllLines(SettingsFilePath, lines)
        Catch ex As IOException
            Debug.WriteLine($"Could not save {SettingsFilePath}: {ex.Message}")
        End Try
    End Sub

    ' Each system's own folders, made in the app folder only
    Private Shared Sub EnsureSystemFolders()
        For Each systemKey In _systemOrder
            Try
                For Each folderName In {"Games", "Images", "Manuals", "Info", "Settings"}
                    Directory.CreateDirectory(Path.Combine(SystemRoot(systemKey), folderName))
                Next
            Catch ex As Exception
                Debug.WriteLine($"Could not create the {systemKey} folders: {ex.Message}")
            End Try
        Next
    End Sub

    Private Sub LoadSettings()
        Dim root As String = SystemRoot(_currentSystem)
        GameFolder = Path.Combine(root, "Games")
        ImageFolder = Path.Combine(root, "Images")
        ManualFolder = Path.Combine(root, "Manuals")
        InfoFolder = Path.Combine(root, "Info")
        _favourites.Clear()

        Dim lines = ReadSettingsLines()
        If lines(0).Trim() <> "" Then GameFolder = ResolveFolder(lines(0).Trim())
        If lines(1).Trim() <> "" Then ImageFolder = ResolveFolder(lines(1).Trim())
        If lines(2).Trim() <> "" Then ManualFolder = ResolveFolder(lines(2).Trim())
        For Each line In lines.Skip(5)
            If line.StartsWith(INFO_FOLDER_PREFIX) AndAlso line.Length > INFO_FOLDER_PREFIX.Length Then
                InfoFolder = ResolveFolder(line.Substring(INFO_FOLDER_PREFIX.Length).Trim())
            ElseIf line.StartsWith(FAVOURITE_PREFIX) AndAlso line.Length > FAVOURITE_PREFIX.Length Then
                _favourites.Add(line.Substring(FAVOURITE_PREFIX.Length))
            End If
        Next

        For Each folder In {GameFolder, ImageFolder, ManualFolder, InfoFolder}
            Try
                Directory.CreateDirectory(folder)
            Catch ex As Exception
                Debug.WriteLine($"Could not create {folder}: {ex.Message}")
            End Try
        Next

        If _gameFolderWatcher Is Nothing Then
            InitializeGameFolderWatcher()
        ElseIf Directory.Exists(GameFolder) Then
            _gameFolderWatcher.Path = GameFolder
        End If
    End Sub

    Private Sub SaveFavourites()
        Dim lines = ReadSettingsLines()
        Dim kept As New List(Of String)(lines.Take(5))
        kept.AddRange(lines.Skip(5).Where(Function(l) Not l.StartsWith(FAVOURITE_PREFIX)))
        kept.AddRange(_favourites.OrderBy(Function(g) g, StringComparer.OrdinalIgnoreCase).Select(Function(g) FAVOURITE_PREFIX & g))
        WriteSettingsLines(kept)
    End Sub

    Private Sub SaveCurrentSystem()
        Try
            File.WriteAllLines(_appSettingsPath, {SYSTEM_PREFIX & _currentSystem})
        Catch ex As IOException
            Debug.WriteLine($"Could not save the system choice: {ex.Message}")
        End Try
    End Sub

    ' ===== FIRST RUN OF v1.3: the games set up in v1.2 are given to one system =====
    ' v1.2 kept one settings.txt in the app folder. Its folders are used, where they
    ' are, for the system chosen here; nothing is moved. The old file is renamed.
    Private Sub MoveToSystemLayout()
        If File.Exists(_appSettingsPath) Then
            Try
                Dim line As String = File.ReadAllLines(_appSettingsPath).FirstOrDefault(Function(l) l.StartsWith(SYSTEM_PREFIX))
                If line IsNot Nothing AndAlso _systemNames.ContainsKey(line.Substring(SYSTEM_PREFIX.Length).Trim()) Then
                    _currentSystem = line.Substring(SYSTEM_PREFIX.Length).Trim()
                End If
            Catch ex As IOException
                Debug.WriteLine($"Could not read {_appSettingsPath}: {ex.Message}")
            End Try
            Return
        End If

        Dim app As String = Application.StartupPath
        Dim oldSettings As String = Path.Combine(app, "settings.txt")
        Dim oldGames As String = Path.Combine(app, "Games")
        Dim hadOldGames As Boolean = File.Exists(oldSettings) OrElse
            (Directory.Exists(oldGames) AndAlso Directory.EnumerateFiles(oldGames, "*.uef", SearchOption.AllDirectories).Any())
        If hadOldGames Then
            Dim chosen As String = AskWhichSystem()
            Dim oldLines As String() = {}
            Try
                If File.Exists(oldSettings) Then oldLines = File.ReadAllLines(oldSettings)
            Catch ex As IOException
                Debug.WriteLine($"Could not read {oldSettings}: {ex.Message}")
            End Try
            Dim oldLine = Function(index As Integer, fallback As String) As String
                              Dim value As String = If(oldLines.Length > index, oldLines(index).Trim(), "")
                              Return ResolveFolder(If(value = "", fallback, value))
                          End Function
            _currentSystem = chosen
            Dim lines As New List(Of String) From {
                oldLine(0, "Games"), oldLine(1, "Images"), oldLine(2, "Manuals"),
                If(oldLines.Length > 3, oldLines(3).Trim(), "True"),
                If(oldLines.Length > 4, oldLines(4).Trim(), "")}
            WriteSettingsLines(lines)
            Try
                If File.Exists(oldSettings) Then
                    Dim keptAs As String = Path.Combine(app, "settings_v1.2.txt")
                    If File.Exists(keptAs) Then File.Delete(keptAs)
                    File.Move(oldSettings, keptAs)
                End If
            Catch ex As IOException
                Debug.WriteLine($"Could not rename {oldSettings}: {ex.Message}")
            End Try
        End If
        SaveCurrentSystem()
    End Sub

    Private Function AskWhichSystem() As String
        Using dialog As New Form() With {
            .Text = "Acorn Game Loader " & APP_VERSION, .FormBorderStyle = FormBorderStyle.FixedDialog,
            .MaximizeBox = False, .MinimizeBox = False, .StartPosition = FormStartPosition.CenterScreen,
            .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Font = Me.Font, .ShowInTaskbar = True}
            Dim column As New FlowLayoutPanel() With {.FlowDirection = FlowDirection.TopDown, .AutoSize = True, .Padding = New Padding(16)}
            column.Controls.Add(New Label() With {
                .AutoSize = True, .MaximumSize = New Size(420, 0), .Margin = New Padding(0, 0, 0, 12),
                .Text = "This version keeps the Atom, Electron, BBC Model B and BBC Master separately, each with its own games, " &
                        "pictures, manuals and info." & Environment.NewLine & Environment.NewLine &
                        "Which machine are the games you already have for? They stay in the folders they are in now. " &
                        "You can change system at any time from the System menu."})
            Dim choices As New List(Of RadioButton)
            For Each systemKey In _systemOrder
                Dim choice As New RadioButton() With {.Text = _systemNames(systemKey), .Tag = systemKey, .AutoSize = True,
                                                      .Checked = (systemKey = "ModelB")}
                choices.Add(choice)
                column.Controls.Add(choice)
            Next
            Dim okChoice As New Button() With {.Text = "OK", .DialogResult = DialogResult.OK, .AutoSize = True, .Margin = New Padding(0, 12, 0, 0)}
            column.Controls.Add(okChoice)
            dialog.Controls.Add(column)
            dialog.AcceptButton = okChoice
            dialog.ShowDialog()
            Dim picked = choices.FirstOrDefault(Function(c) c.Checked)
            Return If(picked Is Nothing, "ModelB", CStr(picked.Tag))
        End Using
    End Function

    ' ===== SYSTEM MENU =====

    Private Function SystemTitle() As String
        Dim gameCount As String = $"{_allGames.Count:N0} game{If(_allGames.Count = 1, "", "s")}"
        If ListBox1.Items.Count <> _allGames.Count Then gameCount = $"{ListBox1.Items.Count:N0} of {gameCount} shown"
        Return $"Acorn Game Loader - v{APP_VERSION} - {_systemNames(_currentSystem)} - {gameCount}"
    End Function

    Private Function BuildSystemMenu() As ToolStripMenuItem
        Dim systemMenu As New ToolStripMenuItem("System")
        For Each systemKey In _systemOrder
            Dim key As String = systemKey
            Dim item As New ToolStripMenuItem(_systemNames(key)) With {.Checked = (key = _currentSystem), .Tag = key}
            AddHandler item.Click, Sub(sender, e)
                                       If SwitchSystem(key) Then
                                           For Each other In systemMenu.DropDownItems.OfType(Of ToolStripMenuItem)()
                                               If other.Tag IsNot Nothing Then other.Checked = (other Is sender)
                                           Next
                                           UpdateTapeMenu()
                                       End If
                                   End Sub
            systemMenu.DropDownItems.Add(item)
        Next
        systemMenu.DropDownItems.Add(New ToolStripSeparator())
        _invertMenuItem = New ToolStripMenuItem("Invert Signal") With {.Checked = InvertSignal(),
            .ToolTipText = "Turns the tape signal upside down for this system. Try it if a machine sees the tape but never loads it."}
        AddHandler _invertMenuItem.Click, Sub(sender, e)
                                              If IsTapePlaying() Then
                                                  MessageBox.Show("Eject the tape before changing this.", "Invert Signal", MessageBoxButtons.OK, MessageBoxIcon.Information)
                                                  Return
                                              End If
                                              SetInvertSignal(Not InvertSignal())
                                              _invertMenuItem.Checked = InvertSignal()
                                          End Sub
        systemMenu.DropDownItems.Add(_invertMenuItem)

        ' BBC and Electron: a smooth sine wave instead of a square one (the Atom's is always sine)
        _sineMenuItem = New ToolStripMenuItem("Sine Wave Output") With {
            .ToolTipText = "Plays the tape as a smooth sine wave instead of a square wave. Try it if a machine loads unreliably."}
        AddHandler _sineMenuItem.Click, Sub(sender, e)
                                            If IsTapePlaying() Then
                                                MessageBox.Show("Eject the tape before changing this.", "Sine Wave Output", MessageBoxButtons.OK, MessageBoxIcon.Information)
                                                Return
                                            End If
                                            WriteTapeOption(SINE_PREFIX, If(SineOutput(), "0", "1"))
                                            UpdateTapeMenu()
                                        End Sub
        systemMenu.DropDownItems.Add(_sineMenuItem)

        ' Short Leader, for testing: less of each lead tone, so a tape starts sooner
        _leaderMenuItem = New ToolStripMenuItem("Short Leader (Test)") With {
            .ToolTipText = "Plays less of each lead tone before the blocks. For testing: if loading becomes unreliable, go back to 100%."}
        For Each share In LEADER_CHOICES
            Dim chosen As Integer = share
            Dim choice As New ToolStripMenuItem($"{share}%") With {.Tag = share}
            AddHandler choice.Click, Sub(sender, e)
                                         If IsTapePlaying() Then
                                             MessageBox.Show("Eject the tape before changing this.", "Short Leader", MessageBoxButtons.OK, MessageBoxIcon.Information)
                                             Return
                                         End If
                                         WriteTapeOption(LEADER_PREFIX, chosen.ToString())
                                         UpdateTapeMenu()
                                     End Sub
            _leaderMenuItem.DropDownItems.Add(choice)
        Next
        systemMenu.DropDownItems.Add(_leaderMenuItem)

        ' Atom Fast Load: Off, Fast, Turbo or Ultra, shown only for the Atom
        _fastMenuItem = New ToolStripMenuItem("Atom Fast Load") With {
            .ToolTipText = "Sends a small loader at normal speed, which then loads the game many times faster. For .atm files and Atom files with no extension."}
        For level As Integer = 0 To FAST_LEVEL_NAMES.Length - 1
            Dim chosen As Integer = level
            Dim choice As New ToolStripMenuItem(FAST_LEVEL_NAMES(level)) With {.Tag = level}
            AddHandler choice.Click, Sub(sender, e)
                                         If IsTapePlaying() Then
                                             MessageBox.Show("Eject the tape before changing this.", "Atom Fast Load", MessageBoxButtons.OK, MessageBoxIcon.Information)
                                             Return
                                         End If
                                         WriteTapeOption(FAST_PREFIX, chosen.ToString())
                                         UpdateTapeMenu()
                                         UpdateFastLoadCombo()
                                         _tapeSummaries.Clear()
                                         If ListBox1.SelectedItem IsNot Nothing Then ShowTapeSummary(ListBox1.SelectedItem.ToString())
                                     End Sub
            _fastMenuItem.DropDownItems.Add(choice)
        Next
        systemMenu.DropDownItems.Add(_fastMenuItem)
        UpdateTapeMenu()
        Return systemMenu
    End Function

    Private Sub UpdateTapeMenu()
        If _invertMenuItem IsNot Nothing Then _invertMenuItem.Checked = InvertSignal()
        If _sineMenuItem IsNot Nothing Then
            _sineMenuItem.Visible = _currentSystem <> "Atom"
            _sineMenuItem.Checked = SineOutput()
        End If
        If _leaderMenuItem IsNot Nothing Then
            Dim share As Integer = LeaderShare()
            For Each choice In _leaderMenuItem.DropDownItems.OfType(Of ToolStripMenuItem)()
                choice.Checked = (CInt(choice.Tag) = share)
            Next
            _leaderMenuItem.Text = If(share < 100, $"Short Leader (Test): {share}%", "Short Leader (Test)")
        End If
        If _fastMenuItem Is Nothing Then Return
        _fastMenuItem.Visible = (_currentSystem = "Atom")
        Dim level As Integer = AtomFastLevel()
        For Each choice In _fastMenuItem.DropDownItems.OfType(Of ToolStripMenuItem)()
            choice.Checked = (CInt(choice.Tag) = level)
        Next
        _fastMenuItem.Text = If(level > 0, $"Atom Fast Load: {FAST_LEVEL_NAMES(level)}", "Atom Fast Load: Off")
        _fastMenuItem.ToolTipText = "The speed for games without their own. In Edit Mode a game can have its own speed, from the box by the tape controls or the right-click menu."
    End Sub

    ' ===== TAPE OPTIONS (per system, in its Settings folder) =====
    ' The Atom plays inverted unless told otherwise: that is how it loaded on a real
    ' Atom with a standard Acorn cassette lead. The other systems play as before.
    Private _invertMenuItem As ToolStripMenuItem = Nothing
    Private _fastMenuItem As ToolStripMenuItem = Nothing
    Private Const INVERT_PREFIX As String = "invert="
    Private Const FAST_PREFIX As String = "fast="
    Private Const SINE_PREFIX As String = "sine="
    Private Const LEADER_PREFIX As String = "leader="
    Private Shared ReadOnly LEADER_CHOICES As Integer() = {100, 50, 25}
    Private _sineMenuItem As ToolStripMenuItem = Nothing
    Private _leaderMenuItem As ToolStripMenuItem = Nothing

    Private Function SineOutput() As Boolean
        Return _currentSystem <> "Atom" AndAlso ReadTapeOption(SINE_PREFIX) = "1"
    End Function

    ' The share of each lead tone played, 100 unless Short Leader is chosen
    Private Function LeaderShare() As Integer
        Dim share As Integer
        If Integer.TryParse(ReadTapeOption(LEADER_PREFIX), share) AndAlso LEADER_CHOICES.Contains(share) Then Return share
        Return 100
    End Function
    Private Shared ReadOnly FAST_LEVEL_NAMES As String() = {"Off", "Fast", "Turbo", "Ultra"}

    Private Function TapeOptionsPath() As String
        Return Path.Combine(SystemSettingsFolder(_currentSystem), "tape_options.txt")
    End Function

    Private Function ReadTapeOption(prefix As String) As String
        Try
            If File.Exists(TapeOptionsPath()) Then
                For Each line In File.ReadAllLines(TapeOptionsPath())
                    If line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) Then Return line.Substring(prefix.Length).Trim()
                Next
            End If
        Catch ex As Exception
            Debug.WriteLine($"Could not read the tape options: {ex.Message}")
        End Try
        Return Nothing
    End Function

    Private Sub WriteTapeOption(prefix As String, value As String)
        Try
            Directory.CreateDirectory(SystemSettingsFolder(_currentSystem))
            Dim lines As New List(Of String)
            If File.Exists(TapeOptionsPath()) Then
                lines.AddRange(File.ReadAllLines(TapeOptionsPath()).Where(Function(l) Not l.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            End If
            lines.Add(prefix & value)
            File.WriteAllLines(TapeOptionsPath(), lines)
        Catch ex As Exception
            MessageBox.Show($"Could not save the setting: {ex.Message}", "Tape Options", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
    End Sub

    Private Function InvertSignal() As Boolean
        Dim saved As String = ReadTapeOption(INVERT_PREFIX)
        If saved Is Nothing Then Return _currentSystem = "Atom"
        Return saved = "1"
    End Function

    Private Sub SetInvertSignal(value As Boolean)
        WriteTapeOption(INVERT_PREFIX, If(value, "1", "0"))
    End Sub

    ' 0 Off, 1 Fast, 2 Turbo, 3 Ultra; only ever used on the Atom
    Private Function AtomFastLevel() As Integer
        If _currentSystem <> "Atom" Then Return 0
        Dim level As Integer
        If Integer.TryParse(ReadTapeOption(FAST_PREFIX), level) AndAlso level >= 0 AndAlso level < FAST_LEVEL_NAMES.Length Then Return level
        Return FAST_DEFAULT_LEVEL
    End Function

    ' ===== FAST LOAD FOR EACH GAME (Atom) =====
    ' Each game can have its own speed, or none, kept in the Atom's Settings folder;
    ' games without one use the speed chosen in the System menu (Ultra to start with).
    Private Const FAST_DEFAULT_LEVEL As Integer = 3
    Private ReadOnly _gameFastLevels As New Dictionary(Of String, Integer)(StringComparer.OrdinalIgnoreCase)
    Private _gameFastLevelsSystem As String = ""
    Private _fastLoadCombo As ComboBox = Nothing
    Private _tapeProgress As ProgressBar = Nothing
    Private _playingSeconds As Double = 0

    ' The progress bar, and while playing how far through and how long is left
    Private Sub SetTapeProgress(block As Integer)
        If _tapeProgress Is Nothing Then Return
        Dim percent As Integer = If(totalBlocks > 0, CInt(Math.Floor(100.0 * Math.Min(block, totalBlocks) / totalBlocks)), 0)
        _tapeProgress.Value = Math.Max(0, Math.Min(100, percent))
    End Sub
    Private _updatingFastCombo As Boolean = False

    Private Function GameFastLevelsPath() As String
        Return Path.Combine(SystemSettingsFolder(_currentSystem), "fastload_games.txt")
    End Function

    Private Sub LoadGameFastLevels()
        If _gameFastLevelsSystem = _currentSystem Then Return
        _gameFastLevels.Clear()
        _gameFastLevelsSystem = _currentSystem
        Try
            If File.Exists(GameFastLevelsPath()) Then
                For Each line In File.ReadAllLines(GameFastLevelsPath())
                    Dim parts = line.Split(vbTab(0))
                    Dim level As Integer
                    If parts.Length = 2 AndAlso Integer.TryParse(parts(1), level) AndAlso level >= 0 AndAlso level < FAST_LEVEL_NAMES.Length Then
                        _gameFastLevels(parts(0)) = level
                    End If
                Next
            End If
        Catch ex As Exception
            Debug.WriteLine($"Could not read the fast load settings: {ex.Message}")
        End Try
    End Sub

    Private Sub SaveGameFastLevels()
        Try
            Directory.CreateDirectory(SystemSettingsFolder(_currentSystem))
            File.WriteAllLines(GameFastLevelsPath(), _gameFastLevels.Select(Function(pair) pair.Key & vbTab & pair.Value.ToString()))
        Catch ex As Exception
            MessageBox.Show($"Could not save the fast load setting: {ex.Message}", "Fast Load", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
    End Sub

    ' The game's own speed, or -1 when it uses the System menu's
    Private Function GameFastSetting(game As String) As Integer
        LoadGameFastLevels()
        Dim level As Integer
        If game IsNot Nothing AndAlso _gameFastLevels.TryGetValue(game, level) Then Return level
        Return -1
    End Function

    ' The speed a game loads at: its own, or the System menu's
    Private Function FastLevelFor(game As String) As Integer
        If _currentSystem <> "Atom" Then Return 0
        Dim own As Integer = GameFastSetting(game)
        Return If(own >= 0, own, AtomFastLevel())
    End Function

    ' level -1 takes the games back to the System menu's speed
    Private Sub SetGameFastLevel(games As List(Of String), level As Integer)
        If IsTapePlaying() Then
            MessageBox.Show("Eject the tape before changing this.", "Fast Load", MessageBoxButtons.OK, MessageBoxIcon.Information)
            UpdateFastLoadCombo()
            Return
        End If
        LoadGameFastLevels()
        For Each game In games
            If level < 0 Then _gameFastLevels.Remove(game) Else _gameFastLevels(game) = level
        Next
        SaveGameFastLevels()
        UpdateFastLoadCombo()
        If ListBox1.SelectedItem IsNot Nothing Then ShowTapeSummary(ListBox1.SelectedItem.ToString())
    End Sub

    Private Sub FillFastLoadMenu(menu As ToolStripMenuItem, games As List(Of String))
        menu.DropDownItems.Clear()
        For level As Integer = -1 To FAST_LEVEL_NAMES.Length - 1
            Dim chosen As Integer = level
            Dim caption As String = If(level < 0, $"Default ({FAST_LEVEL_NAMES(AtomFastLevel())})", FAST_LEVEL_NAMES(level))
            Dim item As New ToolStripMenuItem(caption) With {.Checked = games.All(Function(g) GameFastSetting(g) = chosen)}
            AddHandler item.Click, Sub(sender, e) SetGameFastLevel(games, chosen)
            menu.DropDownItems.Add(item)
            If level < 0 Then menu.DropDownItems.Add(New ToolStripSeparator())
        Next
    End Sub

    ' Edit Mode, Atom: the picked game's speed, in the gap between Tape Control and Tape Counter
    Private Sub AddFastLoadControls()
        _fastLoadCombo = New ComboBox() With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 96, .Visible = False}
        Dim fastTips As New ToolTip()
        fastTips.SetToolTip(_fastLoadCombo, "Fast load speed for this game. Default uses the speed in the System menu.")
        AddHandler _fastLoadCombo.SelectedIndexChanged, Sub(sender, e)
                                                            If _updatingFastCombo OrElse _fastLoadCombo.SelectedIndex < 0 Then Return
                                                            Dim games = SelectedGames()
                                                            If games.Count > 0 Then SetGameFastLevel(games, _fastLoadCombo.SelectedIndex - 1)
                                                        End Sub
        Me.Controls.Add(_fastLoadCombo)
        ' Shift and Ctrl picks change the selection without changing the first game
        AddHandler ListBox1.SelectedIndexChanged, Sub(sender, e) UpdateFastLoadCombo()
        Dim gapWidth As Integer = GroupBox2.Left - GroupBox3.Right
        _fastLoadCombo.Width = Math.Min(100, gapWidth - 6)
        _fastLoadCombo.Left = GroupBox3.Right + (gapWidth - _fastLoadCombo.Width) \ 2
        _fastLoadCombo.Top = GroupBox3.Top + BtnEject.Top + (BtnEject.Height - _fastLoadCombo.Height) \ 2
        _fastLoadCombo.BringToFront()

        ' The tape's progress, under it
        _tapeProgress = New ProgressBar() With {.Minimum = 0, .Maximum = 100, .Style = ProgressBarStyle.Continuous,
                                                .Size = New Size(_fastLoadCombo.Width, 12)}
        _tapeProgress.Location = New Point(_fastLoadCombo.Left, GroupBox3.Bottom - _tapeProgress.Height - 2)
        Dim progressTips As New ToolTip()
        progressTips.SetToolTip(_tapeProgress, "How much of the tape has played")
        Me.Controls.Add(_tapeProgress)
        _tapeProgress.BringToFront()
    End Sub

    Private Sub UpdateFastLoadCombo()
        If _fastLoadCombo Is Nothing Then Return
        Dim games = SelectedGames()
        Dim wanted As Boolean = _editModeEnabled AndAlso _currentSystem = "Atom" AndAlso games.Count > 0
        _fastLoadCombo.Visible = wanted
        If Not wanted Then Return
        _updatingFastCombo = True
        _fastLoadCombo.Items.Clear()
        _fastLoadCombo.Items.Add($"Load: Default ({FAST_LEVEL_NAMES(AtomFastLevel())})")
        For Each fastName In FAST_LEVEL_NAMES
            _fastLoadCombo.Items.Add("Load: " & fastName)
        Next
        Dim first As Integer = GameFastSetting(games(0))
        _fastLoadCombo.SelectedIndex = If(games.All(Function(g) GameFastSetting(g) = first), first + 1, -1)
        _updatingFastCombo = False
    End Sub

    Private Function SwitchSystem(systemKey As String) As Boolean
        If systemKey = _currentSystem Then Return True
        If IsTapePlaying() Then
            MessageBox.Show("Eject the tape before changing system.", "System", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return False
        End If
        If _downloading Then
            MessageBox.Show("Wait for the game info download to finish before changing system.", "System",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return False
        End If
        SaveShownText()
        SaveLastGame()
        _currentSystem = systemKey
        SaveCurrentSystem()
        _tapeSummaries.Clear()
        LoadSettings()
        _lastSelectedGame = ""
        ListBox1.ClearSelected()
        LoadGames()
        RestoreLastGame()
        UpdateFastLoadCombo()
        Return True
    End Function

    Private Sub RestoreLastGame()
        Dim lines = ReadSettingsLines()
        Dim remember As Boolean
        If Boolean.TryParse(lines(3), remember) AndAlso remember AndAlso lines(4) <> "" Then
            Dim index = ListBox1.Items.IndexOf(lines(4))
            If index >= 0 Then
                ListBox1.ClearSelected()
                ListBox1.SelectedIndex = index
                _lastSelectedGame = ""
                ListBox1_SelectedIndexChanged(ListBox1, EventArgs.Empty)
                Return
            End If
        End If
        If ListBox1.Items.Count > 0 Then
            ListBox1.ClearSelected()
            ListBox1.SelectedIndex = 0
        Else
            ShowNoGame()
        End If
    End Sub

    Private Sub SaveLastGame()
        Dim lines = ReadSettingsLines()
        Dim remember As Boolean
        If Not Boolean.TryParse(lines(3), remember) OrElse Not remember Then Return
        lines(4) = If(ListBox1.SelectedItem?.ToString(), "")
        WriteSettingsLines(lines)
    End Sub

    ' ===== GAME DETAILS: tidy names, year, publisher and genre =====

    Private Class GameDetails
        Public Year As String = ""
        Public Publisher As String = ""
        Public Genre As String = ""
        Public Memory As String = ""      ' Atom only: the memory it needs, such as 6K+6K
        ' The genres, tidied, worked out once (the list draws them on every repaint)
        Public Genres As List(Of String) = Nothing
    End Class

    Private Const VIEW_ALL As String = "All Games"
    Private Const VIEW_FAVOURITES As String = "Favourites"
    Private Const VIEW_STANDARD_ATOM As String = "Runs on a 12K Atom"
    Private ReadOnly _favourites As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _gameDetails As New Dictionary(Of String, GameDetails)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _displayNames As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _searchTexts As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _titleOverrides As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    Private _listHeader As Panel = Nothing
    Private _viewCombo As ComboBox = Nothing
    Private _updatingView As Boolean = False
    Private _lastViewIndex As Integer = 0
    Private Const HEADER_HEIGHT As Integer = 18
    Private Const YEAR_COLUMN_WIDTH As Integer = 48

    ' A heading in the view list, such as "Genres": drawn with a line above it, never chosen
    Private Class ViewHeading
        Private ReadOnly _caption As String
        Public Sub New(value As String)
            _caption = value
        End Sub
        Public Overrides Function ToString() As String
            Return _caption
        End Function
    End Class

    Private Class GenreChoice
        Public ReadOnly Name As String
        Public Sub New(value As String)
            Name = value
        End Sub
        Public Overrides Function ToString() As String
            Return Name
        End Function
    End Class

    Private ReadOnly Property TitlesPath As String
        Get
            Return Path.Combine(SystemSettingsFolder(_currentSystem), "titles.txt")
        End Get
    End Property

    Private Sub LoadTitleOverrides()
        _titleOverrides.Clear()
        Try
            If File.Exists(TitlesPath) Then
                For Each line In File.ReadAllLines(TitlesPath)
                    Dim parts = line.Split(vbTab(0))
                    If parts.Length = 2 AndAlso parts(0) <> "" AndAlso parts(1).Trim() <> "" Then _titleOverrides(parts(0)) = parts(1).Trim()
                Next
            End If
        Catch ex As IOException
            Debug.WriteLine($"Could not read titles: {ex.Message}")
        End Try
    End Sub

    Private Sub SaveTitleOverrides()
        Try
            Directory.CreateDirectory(Path.GetDirectoryName(TitlesPath))
            File.WriteAllLines(TitlesPath, _titleOverrides.Select(Function(pair) pair.Key & vbTab & pair.Value))
        Catch ex As IOException
            MessageBox.Show($"Could not save the title: {ex.Message}", "Edit Details", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
    End Sub

    ' Words such as (Disc 1) or (Side B) that are kept when other brackets are dropped
    Private Shared ReadOnly _keepBrackets As New Regex(
        "\b(dis[ck]|side|part|tape|cass(ette)?|file|load|level)\b", RegexOptions.IgnoreCase)
    ' Words some collections add to say which machine a file is for (only at the ends)
    Private Shared ReadOnly _machineWords As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "bbc", "beeb", "electron", "elk", "master128", "m128", "bbcb", "bbcmicro"}
    Private Shared ReadOnly _smallWords As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "a", "an", "and", "the", "of", "at", "in", "on", "to", "for", "or", "by",
        "vs", "with", "from", "into", "but", "nor", "as", "de"}

    Private Shared Function DropMachineWords(words As List(Of String)) As List(Of String)
        Dim kept As New List(Of String)(words)
        While kept.Count > 1
            If _machineWords.Contains(kept(kept.Count - 1)) Then
                kept.RemoveAt(kept.Count - 1)
            ElseIf _machineWords.Contains(kept(0)) Then
                kept.RemoveAt(0)
            Else
                Exit While
            End If
        End While
        Return kept
    End Function

    ' "chuckie_egg_bbc" becomes "Chuckie Egg". A name without underscores that is
    ' not all lower case is left as it is, apart from a machine name on the end.
    Private Shared Function TidyTitle(fileName As String) As String
        Dim title As String = Regex.Split(fileName, "\s*[(\[]")(0).Trim()
        Dim rest As String = If(fileName.StartsWith(title), fileName.Substring(title.Length), "").Replace("_", " ").Trim()
        Dim spaced As String = Regex.Replace(title.Replace("_", " "), "\s+", " ").Trim()
        Dim words As List(Of String) = DropMachineWords(spaced.Split({" "c}, StringSplitOptions.RemoveEmptyEntries).ToList())
        If title.Contains("_") OrElse (title = title.ToLowerInvariant() AndAlso title.Any(Function(c) Char.IsLetter(c))) Then
            Dim out As New List(Of String)
            For Each word In words
                Dim lower As String = word.ToLowerInvariant()
                Dim startsPart As Boolean = out.Count = 0 OrElse out(out.Count - 1) = "-" OrElse out(out.Count - 1).EndsWith(":")
                If _smallWords.Contains(lower) AndAlso Not startsPart Then
                    out.Add(lower)
                ElseIf lower = "ii" OrElse lower = "iii" OrElse lower = "iv" OrElse Regex.IsMatch(lower, "^\d+d$") Then
                    out.Add(word.ToUpperInvariant())
                Else
                    out.Add(Char.ToUpperInvariant(word(0)) & word.Substring(1))
                End If
            Next
            words = out
        End If
        Dim tidied As String = String.Join(" ", words) & If(rest = "", "", " " & rest)
        Return If(tidied.Trim() = "", fileName, tidied.Trim())
    End Function

    ' The tidy title without years, publishers and flags in brackets
    Private Shared Function CleanTitle(fileName As String) As String
        Dim tidied As String = TidyTitle(fileName)
        Dim cleaned As String = Regex.Replace(tidied, "\s*[\(\[]([^\)\]]*)[\)\]]",
            Function(m) If(_keepBrackets.IsMatch(m.Groups(1).Value), " (" & m.Groups(1).Value.Trim() & ")", ""))
        cleaned = Regex.Replace(cleaned, "\s{2,}", " ").Trim()
        Return If(cleaned = "", tidied, cleaned)
    End Function

    Private Function DisplayName(game As String) As String
        Dim known As String = Nothing
        If _displayNames.TryGetValue(game, known) Then Return known
        Return CleanTitle(game)
    End Function

    Private Function DetailsFor(game As String) As GameDetails
        Dim details As GameDetails = Nothing
        If _gameDetails.TryGetValue(game, details) Then Return details
        Return New GameDetails()
    End Function

    Private Function InfoPathFor(game As String) As String
        Return Path.Combine(InfoFolder, game & ".txt")
    End Function

    ' Year, publisher and genre from each game's info file, and from a name such as
    ' "Game (1984)(Superior)" when the info file does not say
    Private Sub LoadGameDetails()
        _gameDetails.Clear()
        _knownGenres = Nothing
        _displayNames.Clear()
        _searchTexts.Clear()
        LoadTitleOverrides()

        Dim infoFiles As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Try
            If Directory.Exists(InfoFolder) Then
                For Each infoFile In Directory.EnumerateFiles(InfoFolder, "*.txt")
                    infoFiles.Add(Path.GetFileNameWithoutExtension(infoFile))
                Next
            End If
        Catch ex As Exception
            Debug.WriteLine($"Could not list {InfoFolder}: {ex.Message}")
        End Try

        For Each game In _allGames
            Dim details As GameDetails = If(infoFiles.Contains(game), ReadInfoDetails(InfoPathFor(game)), New GameDetails())
            Dim archived As AtomArchiveEntry = Nothing
            If _archiveEntries.TryGetValue(game, archived) Then
                If details.Publisher = "" Then details.Publisher = ArchiveTitle(archived.Publisher)
                If details.Genre = "" Then details.Genre = archived.Genre
            End If
            If ShowMemoryColumn AndAlso details.Memory = "" Then details.Memory = AtomMemoryFor(game, archived)
            Dim tosec = Regex.Match(game, "\((19\d\d|20\d\d)[^)]*\)(?:\(([^)]+)\))?")
            If tosec.Success Then
                If details.Year = "" Then details.Year = tosec.Groups(1).Value
                If details.Publisher = "" AndAlso tosec.Groups(2).Success AndAlso tosec.Groups(2).Value <> "-" Then
                    details.Publisher = tosec.Groups(2).Value
                End If
            End If
            _gameDetails(game) = details
            Dim shownName As String = Nothing
            If Not _titleOverrides.TryGetValue(game, shownName) Then shownName = If(archived IsNot Nothing, game, CleanTitle(game))
            _displayNames(game) = shownName
            _searchTexts(game) = String.Join(" ", {game, shownName, details.Year, details.Publisher, details.Memory,
                                                  String.Join(" ", GenresOf(details)),
                                                  If(archived IsNot Nothing, String.Join(" ", archived.Collections) & " " & archived.Number.ToString(), "")}).ToLowerInvariant()
        Next
    End Sub

    Private Shared Function ReadInfoDetails(infoPath As String) As GameDetails
        Dim details As New GameDetails()
        Dim developer As String = ""
        Try
            For Each line In File.ReadLines(infoPath)
                If line.StartsWith("About:", StringComparison.OrdinalIgnoreCase) Then Exit For
                Dim colon As Integer = line.IndexOf(":"c)
                If colon < 0 Then Continue For
                Dim value As String = line.Substring(colon + 1).Trim()
                Select Case line.Substring(0, colon).Trim().ToLowerInvariant()
                    Case "year" : If details.Year = "" Then details.Year = value
                    Case "publisher" : If details.Publisher = "" Then details.Publisher = value
                    Case "developer" : If developer = "" Then developer = value
                    Case "genre" : If details.Genre = "" Then details.Genre = value
                    Case "memory" : If details.Memory = "" Then details.Memory = value
                End Select
            Next
        Catch ex As IOException
            Debug.WriteLine($"Could not read {infoPath}: {ex.Message}")
        End Try
        If details.Publisher = "" Then details.Publisher = developer
        Return details
    End Function

    ' Genres: spellings of the same genre, such as "shoot 'em up" and "Shoot-'em-up",
    ' are shown and grouped as one
    Private Shared ReadOnly _genreNames As New Dictionary(Of String, String) From {
        {"shootemup", "Shoot 'em up"}, {"shootthemup", "Shoot 'em up"}, {"shmup", "Shoot 'em up"},
        {"shooter", "Shoot 'em up"}, {"scrollingshooter", "Shoot 'em up"}, {"fixedshooter", "Shoot 'em up"},
        {"beatemup", "Beat 'em up"}, {"beatthemup", "Beat 'em up"},
        {"platform", "Platform"}, {"platformer", "Platform"},
        {"puzzle", "Puzzle"}, {"action", "Action"}, {"actionadventure", "Action-adventure"},
        {"adventure", "Adventure"}, {"textadventure", "Text adventure"}, {"interactivefiction", "Text adventure"},
        {"graphicadventure", "Graphic adventure"}, {"arcade", "Arcade"},
        {"racing", "Racing"}, {"driving", "Racing"}, {"sport", "Sports"}, {"sports", "Sports"},
        {"strategy", "Strategy"}, {"simulation", "Simulation"}, {"sim", "Simulation"},
        {"spaceflightsimulation", "Space trading"}, {"spacetrading", "Space trading"},
        {"roleplaying", "Role-playing"}, {"rpg", "Role-playing"},
        {"fighting", "Fighting"}, {"maze", "Maze"}, {"pinball", "Pinball"},
        {"board", "Board game"}, {"boardgame", "Board game"}, {"card", "Card game"}, {"cardgame", "Card game"},
        {"educational", "Educational"}, {"education", "Educational"}, {"edutainment", "Educational"},
        {"quiz", "Quiz"}, {"trivia", "Quiz"}, {"music", "Music"}, {"breakout", "Breakout"}
    }

    Private Shared Function GenreKey(genre As String) As String
        Dim key As String = Regex.Replace(genre.ToLowerInvariant(), "[^a-z0-9]", "")
        For Each ending In {"videogames", "videogame", "games", "game"}
            If key.Length > ending.Length AndAlso key.EndsWith(ending) Then
                key = key.Substring(0, key.Length - ending.Length)
                Exit For
            End If
        Next
        If key.EndsWith("s") AndAlso _genreNames.ContainsKey(key.Substring(0, key.Length - 1)) Then key = key.Substring(0, key.Length - 1)
        Return key
    End Function

    Private Shared Function CanonicalGenre(genre As String) As String
        Dim trimmed As String = genre.Trim().Replace("’", "'").Replace("_", " ")
        If trimmed = "" Then Return ""
        Dim named As String = Nothing
        If _genreNames.TryGetValue(GenreKey(trimmed), named) Then Return named
        trimmed = Regex.Replace(trimmed, "\s+", " ")
        Return Char.ToUpperInvariant(trimmed(0)) & trimmed.Substring(1).ToLowerInvariant()
    End Function

    Private Shared Function GenresOf(details As GameDetails) As List(Of String)
        If details.Genres Is Nothing Then
            details.Genres = details.Genre.Split({","c, "/"c, ";"c}, StringSplitOptions.RemoveEmptyEntries).
                Select(Function(g) CanonicalGenre(g)).Where(Function(g) g <> "").
                Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        End If
        Return details.Genres
    End Function

    ' Every genre in the collection plus the common ones, kept until the details are re-read
    Private _knownGenres As List(Of String) = Nothing

    Private Function KnownGenres() As List(Of String)
        If _knownGenres Is Nothing Then
            _knownGenres = _gameDetails.Values.SelectMany(Function(d) GenresOf(d)).
                Concat(_genreNames.Values).
                Distinct(StringComparer.OrdinalIgnoreCase).
                OrderBy(Function(g) g, StringComparer.OrdinalIgnoreCase).ToList()
        End If
        Return _knownGenres
    End Function

    ' ===== THE GAME LIST: columns, view choice and search =====

    Private Sub SetUpGameList()
        _listHeader = New Panel() With {.Height = HEADER_HEIGHT, .BackColor = SystemColors.Control}
        AddHandler _listHeader.Paint, AddressOf PaintListHeader
        ListBox1.Top += HEADER_HEIGHT
        ListBox1.Height -= HEADER_HEIGHT
        _listHeader.Bounds = New Rectangle(ListBox1.Left, ListBox1.Top - HEADER_HEIGHT, ListBox1.Width, HEADER_HEIGHT)
        Me.Controls.Add(_listHeader)

        ListBox1.DrawMode = DrawMode.OwnerDrawFixed
        ListBox1.ItemHeight = ListBox1.Font.Height + 4
        ListBox1.IntegralHeight = False
        AddHandler ListBox1.DrawItem, AddressOf DrawGameRow
        AddHandler ListBox1.Resize, Sub(sender, e)
                                        ListBox1.Invalidate()
                                        _listHeader.Invalidate()
                                    End Sub

        ' The view choice sits at the right-hand end of the search box
        _viewCombo = New ComboBox() With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 130,
                                          .DrawMode = DrawMode.OwnerDrawFixed, .DropDownHeight = 400}
        _viewCombo.Items.AddRange({VIEW_ALL, VIEW_FAVOURITES})
        _viewCombo.SelectedIndex = 0
        AddHandler _viewCombo.DrawItem, AddressOf DrawViewChoice
        AddHandler _viewCombo.SelectedIndexChanged, Sub(sender, e)
                                                        If _updatingView Then Return
                                                        ' A heading cannot be chosen: carry on past it the way the user was going
                                                        If TypeOf _viewCombo.SelectedItem Is ViewHeading Then
                                                            Dim stepBy As Integer = If(_viewCombo.SelectedIndex >= _lastViewIndex, 1, -1)
                                                            Dim index As Integer = _viewCombo.SelectedIndex
                                                            Do
                                                                index += stepBy
                                                            Loop While index >= 0 AndAlso index < _viewCombo.Items.Count AndAlso TypeOf _viewCombo.Items(index) Is ViewHeading
                                                            If index < 0 OrElse index >= _viewCombo.Items.Count Then index = _lastViewIndex
                                                            _viewCombo.SelectedIndex = index
                                                            Return
                                                        End If
                                                        _lastViewIndex = _viewCombo.SelectedIndex
                                                        ApplyGameFilter()
                                                    End Sub
        Dim tips As New ToolTip()
        tips.SetToolTip(_viewCombo, "Show all games, your favourites, or one genre")
        Me.Controls.Add(_viewCombo)
        _viewCombo.Location = New Point(SearchBox.Right - _viewCombo.Width, SearchBox.Top)
        _searchRight = SearchBox.Right

        ' Atom only: the memory a game needs, between the search box and the view choice
        _ramCombo = New ComboBox() With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 84, .DropDownHeight = 300}
        _ramCombo.Items.Add(RAM_ALL)
        _ramCombo.SelectedIndex = 0
        AddHandler _ramCombo.SelectedIndexChanged, Sub(sender, e)
                                                       If _updatingView Then Return
                                                       ApplyGameFilter()
                                                   End Sub
        tips.SetToolTip(_ramCombo, "Show only games that need this much memory (lower text space + graphics memory)")
        Me.Controls.Add(_ramCombo)
        PlaceFilterControls()
        _viewCombo.BringToFront()
        _ramCombo.BringToFront()
        _listHeader.BringToFront()
    End Sub

    ' The view box at the end of the search box, and the RAM box before it on the Atom
    Private _searchRight As Integer = 0
    Private Sub PlaceFilterControls()
        If _viewCombo Is Nothing Then Return
        Dim right As Integer = If(_layoutReady, ListBox1.Right, _searchRight)
        _viewCombo.Location = New Point(right - _viewCombo.Width, SearchBox.Top)
        Dim searchEnd As Integer = _viewCombo.Left - 6
        If _ramCombo IsNot Nothing Then
            _ramCombo.Visible = ShowMemoryColumn
            If ShowMemoryColumn Then
                _ramCombo.Location = New Point(_viewCombo.Left - 6 - _ramCombo.Width, SearchBox.Top)
                searchEnd = _ramCombo.Left - 6
            End If
        End If
        SearchBox.Width = Math.Max(60, searchEnd - SearchBox.Left)
    End Sub

    ' ===== ATOM MEMORY (the RAM column) =====
    ' Written as the Atom Software Archive writes it: lower text space + graphics
    ' memory. 6K+6K is an Atom with all its own RAM fitted (12K); 32K needs an
    ' expansion below #8000, and 8K the extra graphics memory up to #9FFF.
    Private Const RAM_ALL As String = "All RAM"
    Private Const RAM_UNKNOWN As String = "Unknown"
    Private Const RAM_COLUMN_WIDTH As Integer = 62
    Private Shared ReadOnly RAM_SIZES As String() = {"6K+6K", "6K+8K", "32K+6K", "32K+8K"}
    Private _ramCombo As ComboBox = Nothing

    Private ReadOnly Property ShowMemoryColumn As Boolean
        Get
            Return _currentSystem = "Atom"
        End Get
    End Property

    ' From the archive's menu, else from where the game's files load
    Private Function AtomMemoryFor(game As String, archived As AtomArchiveEntry) As String
        Dim ranges As New List(Of Integer())
        If archived IsNot Nothing Then
            If archived.Memory <> "" Then Return archived.Memory
            For Each part In archived.Files
                Dim range As Integer() = AtmRange(part)
                If range IsNot Nothing Then ranges.Add(range)
            Next
        Else
            Dim gameFile As String = Nothing
            If Not _gameFiles.TryGetValue(game, gameFile) Then Return ""
            Dim range As Integer() = AtmRange(gameFile)
            If range IsNot Nothing Then ranges.Add(range)
        End If
        If ranges.Count = 0 Then Return ""
        Dim lower As Boolean = ranges.Any(Function(r) r(0) < &H8000 AndAlso r(0) + r(1) > &H3C00)
        Dim graphics As Boolean = ranges.Any(Function(r) r(0) < &HA000 AndAlso r(0) + r(1) > &H9800)
        Return If(lower, "32K", "6K") & "+" & If(graphics, "8K", "6K")
    End Function

    ' An ATM file's load address and length, from its 22-byte header, or Nothing
    Private Shared Function AtmRange(atmFile As String) As Integer()
        Try
            If Path.GetExtension(atmFile).Equals(".uef", StringComparison.OrdinalIgnoreCase) Then Return Nothing
            Dim header(21) As Byte
            Using stream As New FileStream(atmFile, FileMode.Open, FileAccess.Read, FileShare.Read)
                If stream.Read(header, 0, 22) < 22 Then Return Nothing
                Dim length As Integer = header(20) Or (CInt(header(21)) << 8)
                If stream.Length < 22 + length Then Return Nothing
            End Using
            Return {header(16) Or (CInt(header(17)) << 8), header(20) Or (CInt(header(21)) << 8)}
        Catch ex As Exception
            Return Nothing
        End Try
    End Function

    ' The RAM box offers the sizes the games have, smallest first, and Unknown last
    Private Sub RefreshRamChoices()
        If _ramCombo Is Nothing Then Return
        Dim current As String = If(_ramCombo.SelectedItem?.ToString(), RAM_ALL)
        Dim sizes = _allGames.Select(Function(g) If(DetailsFor(g).Memory = "", RAM_UNKNOWN, DetailsFor(g).Memory)).
            Distinct(StringComparer.OrdinalIgnoreCase).
            OrderBy(Function(s) If(Array.IndexOf(RAM_SIZES, s) >= 0, Array.IndexOf(RAM_SIZES, s), If(s = RAM_UNKNOWN, 1000, 100))).
            ThenBy(Function(s) s).ToList()
        _updatingView = True
        _ramCombo.BeginUpdate()
        _ramCombo.Items.Clear()
        _ramCombo.Items.Add(RAM_ALL)
        For Each sizeName In sizes
            _ramCombo.Items.Add(sizeName)
        Next
        Dim index As Integer = _ramCombo.Items.IndexOf(current)
        _ramCombo.SelectedIndex = If(index >= 0, index, 0)
        _ramCombo.EndUpdate()
        _updatingView = False
        PlaceFilterControls()
        _listHeader?.Invalidate()
    End Sub

    ' Right-click menu: the memory sizes, ticked where all the picked games need it
    Private Sub FillRamMenu(menu As ToolStripMenuItem, games As List(Of String))
        menu.DropDownItems.Clear()
        For Each sizeName In RAM_SIZES
            Dim choice As String = sizeName
            Dim item As New ToolStripMenuItem(choice) With {
                .Checked = games.All(Function(g) String.Equals(DetailsFor(g).Memory, choice, StringComparison.OrdinalIgnoreCase))}
            AddHandler item.Click, Sub(sender, e) SetInfoFieldForGames(games, "Memory", choice, "RAM")
            menu.DropDownItems.Add(item)
        Next
        menu.DropDownItems.Add(New ToolStripSeparator())
        Dim clearItem As New ToolStripMenuItem("As Found in the Files")
        AddHandler clearItem.Click, Sub(sender, e) SetInfoFieldForGames(games, "Memory", "", "RAM")
        menu.DropDownItems.Add(clearItem)
    End Sub

    Private Sub SetInfoFieldForGames(games As List(Of String), field As String, value As String, caption As String)
        SaveShownText()
        Dim failed As New List(Of String)
        For Each game In games
            Try
                WriteInfoFields(game, New Dictionary(Of String, String) From {{field, value}})
            Catch ex As Exception
                failed.Add($"{DisplayName(game)}: {ex.Message}")
            End Try
        Next
        AfterDetailsChanged()
        ShowFailures(failed, caption)
    End Sub

    Private Sub DrawViewChoice(sender As Object, e As DrawItemEventArgs)
        If e.Index < 0 OrElse _viewCombo Is Nothing Then Return
        Dim choice As Object = _viewCombo.Items(e.Index)
        Dim flags As TextFormatFlags = TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix
        If TypeOf choice Is ViewHeading Then
            e.Graphics.FillRectangle(SystemBrushes.Window, e.Bounds)
            e.Graphics.DrawLine(SystemPens.ControlDark, e.Bounds.Left + 2, e.Bounds.Top + 1, e.Bounds.Right - 3, e.Bounds.Top + 1)
            Using bold As New Font(e.Font, FontStyle.Bold)
                TextRenderer.DrawText(e.Graphics, choice.ToString(), bold, New Rectangle(e.Bounds.Left + 2, e.Bounds.Top + 2, e.Bounds.Width - 4, e.Bounds.Height - 2),
                                      SystemColors.GrayText, flags)
            End Using
            Return
        End If
        e.DrawBackground()
        Dim inBox As Boolean = (e.State And DrawItemState.ComboBoxEdit) = DrawItemState.ComboBoxEdit
        Dim indent As Integer = If(TypeOf choice Is GenreChoice AndAlso Not inBox, 10, 0)
        Dim picked As Boolean = (e.State And DrawItemState.Selected) = DrawItemState.Selected
        TextRenderer.DrawText(e.Graphics, choice.ToString(), e.Font, New Rectangle(e.Bounds.Left + 2 + indent, e.Bounds.Top, e.Bounds.Width - 4 - indent, e.Bounds.Height),
                              If(picked, SystemColors.HighlightText, SystemColors.WindowText), flags)
        e.DrawFocusRectangle()
    End Sub

    ' Title, Year, Publisher and Genre column edges for a list of a given width
    ' Title, (RAM on the Atom,) Year, Publisher and Genre column edges for a list of a given width
    Private Function ColumnEdges(listWidth As Integer) As Integer()
        Dim ramWidth As Integer = If(ShowMemoryColumn, RAM_COLUMN_WIDTH, 0)
        Dim rest As Integer = Math.Max(listWidth - YEAR_COLUMN_WIDTH - ramWidth - 8, 100)
        Dim titleWidth As Integer = CInt(rest * 0.5)
        Dim publisherWidth As Integer = CInt(rest * 0.27)
        Dim yearEnd As Integer = titleWidth + ramWidth + YEAR_COLUMN_WIDTH
        If ramWidth > 0 Then Return {0, titleWidth, titleWidth + ramWidth, yearEnd, yearEnd + publisherWidth, listWidth}
        Return {0, titleWidth, yearEnd, yearEnd + publisherWidth, listWidth}
    End Function

    Private Function ColumnHeadings() As String()
        If ShowMemoryColumn Then Return {"Title", "RAM", "Year", "Publisher", "Genre"}
        Return {"Title", "Year", "Publisher", "Genre"}
    End Function

    Private Sub PaintListHeader(sender As Object, e As PaintEventArgs)
        Dim edges = ColumnEdges(ListBox1.ClientSize.Width)
        Dim headings As String() = ColumnHeadings()
        Using boldFont As New Font(ListBox1.Font, FontStyle.Bold)
            For index As Integer = 0 To headings.Length - 1
                Dim cell As New Rectangle(edges(index) + 3, 0, edges(index + 1) - edges(index) - 4, HEADER_HEIGHT)
                TextRenderer.DrawText(e.Graphics, headings(index), boldFont, cell, SystemColors.ControlText,
                                      TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine)
            Next
        End Using
    End Sub

    Private Sub DrawGameRow(sender As Object, e As DrawItemEventArgs)
        If e.Index < 0 OrElse e.Index >= ListBox1.Items.Count Then Return
        e.DrawBackground()
        Dim game As String = ListBox1.Items(e.Index).ToString()
        Dim details As GameDetails = DetailsFor(game)
        Dim picked As Boolean = (e.State And DrawItemState.Selected) = DrawItemState.Selected
        Dim textColour As Color = If(picked, SystemColors.HighlightText, ListBox1.ForeColor)
        Dim edges = ColumnEdges(e.Bounds.Width)
        Dim cellList As New List(Of String) From {If(_favourites.Contains(game), "★ ", "") & DisplayName(game),
                                                  details.Year, details.Publisher, String.Join(", ", GenresOf(details))}
        If ShowMemoryColumn Then cellList.Insert(1, details.Memory)
        Dim cells As String() = cellList.ToArray()
        For index As Integer = 0 To cells.Length - 1
            Dim cell As New Rectangle(e.Bounds.Left + edges(index) + 3, e.Bounds.Top, edges(index + 1) - edges(index) - 4, e.Bounds.Height)
            TextRenderer.DrawText(e.Graphics, cells(index), e.Font, cell, textColour,
                                  TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix)
        Next
        e.DrawFocusRectangle()
    End Sub

    ' Rebuilds the view list: All Games, Favourites, then each genre found
    Private Sub RefreshViewChoices()
        If _viewCombo Is Nothing Then Return
        RefreshRamChoices()
        Dim current As String = If(_viewCombo.SelectedItem?.ToString(), VIEW_ALL)
        Dim currentIsGenre As Boolean = TypeOf _viewCombo.SelectedItem Is GenreChoice
        Dim genres = _gameDetails.Values.SelectMany(Function(d) GenresOf(d)).
            Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(Function(g) g, StringComparer.OrdinalIgnoreCase).ToList()

        _updatingView = True
        _viewCombo.BeginUpdate()
        _viewCombo.Items.Clear()
        _viewCombo.Items.Add(VIEW_ALL)
        _viewCombo.Items.Add(VIEW_FAVOURITES)
        ' The archive says what each title needs: this hides those a standard Atom
        ' (12K, no extra ROMs or hardware) can't run
        If _archiveEntries.Count > 0 Then _viewCombo.Items.Add(VIEW_STANDARD_ATOM)
        If genres.Count > 0 Then _viewCombo.Items.Add(New ViewHeading("Genres"))
        For Each genre In genres
            _viewCombo.Items.Add(New GenreChoice(genre))
        Next
        Dim chosenIndex As Integer = 0
        For position As Integer = 0 To _viewCombo.Items.Count - 1
            Dim item As Object = _viewCombo.Items(position)
            If TypeOf item Is ViewHeading Then Continue For
            If (TypeOf item Is GenreChoice) = currentIsGenre AndAlso item.ToString() = current Then
                chosenIndex = position
                Exit For
            End If
        Next
        _viewCombo.SelectedIndex = chosenIndex
        _lastViewIndex = chosenIndex
        _viewCombo.EndUpdate()
        _updatingView = False
    End Sub

    Private Function InCurrentView(game As String) As Boolean
        If ShowMemoryColumn AndAlso _ramCombo IsNot Nothing AndAlso _ramCombo.SelectedIndex > 0 Then
            Dim wanted As String = _ramCombo.SelectedItem.ToString()
            Dim memory As String = DetailsFor(game).Memory
            If memory = "" Then memory = RAM_UNKNOWN
            If Not String.Equals(memory, wanted, StringComparison.OrdinalIgnoreCase) Then Return False
        End If
        Dim choice As Object = _viewCombo?.SelectedItem
        Dim genre = TryCast(choice, GenreChoice)
        If genre IsNot Nothing Then Return GenresOf(DetailsFor(game)).Contains(genre.Name, StringComparer.OrdinalIgnoreCase)
        If choice IsNot Nothing AndAlso choice.ToString() = VIEW_FAVOURITES Then Return _favourites.Contains(game)
        If choice IsNot Nothing AndAlso choice.ToString() = VIEW_STANDARD_ATOM Then
            Dim archived As AtomArchiveEntry = Nothing
            Return Not _archiveEntries.TryGetValue(game, archived) OrElse archived.Standard
        End If
        Return True
    End Function

    Private Function SearchTextFor(game As String) As String
        Dim known As String = Nothing
        If _searchTexts.TryGetValue(game, known) Then Return known
        Return game.ToLowerInvariant()
    End Function

    Private Sub LoadGames()
        Dim currentSelection As String = If(ListBox1.SelectedItem?.ToString(), String.Empty)

        _allGames.Clear()
        _gameFiles.Clear()
        _archiveEntries.Clear()
        Try
            If Directory.Exists(GameFolder) Then
                ' The Atom Software Archive is listed from its own menu, its files left out
                Dim archiveTop As String = Nothing
                If _currentSystem = "Atom" Then
                    For Each entry In AtomArchiveEntries(archiveTop)
                        _gameFiles(entry.Key) = entry.Files(0)
                        _archiveEntries(entry.Key) = entry
                    Next
                End If
                Dim skip As String = If(archiveTop Is Nothing, Nothing, archiveTop.TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar)
                For Each gameFile In Directory.EnumerateFiles(GameFolder, "*", SearchOption.AllDirectories).
                        Where(Function(f) (skip Is Nothing OrElse Not f.StartsWith(skip, StringComparison.OrdinalIgnoreCase)) AndAlso IsGameFile(f))
                    Dim game As String = Path.GetFileNameWithoutExtension(gameFile)
                    If Not _gameFiles.ContainsKey(game) Then _gameFiles(game) = gameFile
                Next
            End If
        Catch ex As Exception
            MessageBox.Show($"Could not read the games folder: {ex.Message}", "Games", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
        _allGames.AddRange(_gameFiles.Keys)
        LoadGameDetails()
        _allGames.Sort(Function(first, second) String.Compare(DisplayName(first), DisplayName(second), StringComparison.OrdinalIgnoreCase))
        RefreshViewChoices()
        ApplyGameFilter()

        Dim newIndex As Integer = If(currentSelection = "", -1, ListBox1.Items.IndexOf(currentSelection))
        If newIndex >= 0 Then
            ListBox1.ClearSelected()
            ListBox1.SelectedIndex = newIndex
        End If
        If ListBox1.SelectedIndex >= 0 Then
            _lastSelectedGame = ""
            ListBox1_SelectedIndexChanged(ListBox1, EventArgs.Empty)
        Else
            ShowNoGame()
        End If
    End Sub

    ' The archive's titles, read once and again only when its menu changes. Each gets
    ' a name that is safe as a file name, for its pictures and info: the title, with
    ' the publisher added where two titles are the same.
    Private Function AtomArchiveEntries(ByRef archiveTop As String) As List(Of AtomArchiveEntry)
        Dim menuFolder As String = AtomArchive.FindMenu(GameFolder)
        If menuFolder Is Nothing Then Return New List(Of AtomArchiveEntry)
        archiveTop = AtomArchive.ArchiveTop(menuFolder)
        Dim cacheKey As String
        Try
            cacheKey = menuFolder & "|" & File.GetLastWriteTimeUtc(Path.Combine(menuFolder, "MENU2")).Ticks.ToString()
        Catch ex As Exception
            cacheKey = menuFolder
        End Try
        If _archiveCache IsNot Nothing AndAlso _archiveCacheKey = cacheKey Then Return _archiveCache
        Dim entries As List(Of AtomArchiveEntry)
        Try
            entries = AtomArchive.Load(menuFolder)
        Catch ex As Exception
            MessageBox.Show($"Could not read the Atom Software Archive's menu: {ex.Message}", "Games", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            entries = New List(Of AtomArchiveEntry)
        End Try
        Dim titleCounts = entries.GroupBy(Function(e) e.Title, StringComparer.OrdinalIgnoreCase).ToDictionary(Function(g) g.Key, Function(g) g.Count(), StringComparer.OrdinalIgnoreCase)
        Dim used As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each entry In entries
            Dim key As String = ArchiveTitle(entry.Title)
            If titleCounts(entry.Title) > 1 AndAlso entry.Publisher <> "" Then key &= $" ({ArchiveTitle(entry.Publisher)})"
            key = SafeFileName(key)
            If used.Contains(key) Then key = SafeFileName($"{key} {entry.Number}")
            used.Add(key)
            entry.Key = key
        Next
        _archiveCache = entries
        _archiveCacheKey = cacheKey
        Return entries
    End Function

    ' "CYLON ATTACK (JS)" as "Cylon Attack (JS)": words in capitals, bracketed parts kept
    Private Shared Function ArchiveTitle(title As String) As String
        Dim main As String = Regex.Split(title, "\s*[(\[]")(0).Trim()
        Dim rest As String = title.Substring(Math.Min(title.Length, title.IndexOf(main, StringComparison.Ordinal) + main.Length)).Trim()
        Dim words As New List(Of String)
        For Each word In main.Split({" "c}, StringSplitOptions.RemoveEmptyEntries)
            Dim lower As String = word.ToLowerInvariant()
            If words.Count > 0 AndAlso _smallWords.Contains(lower) Then
                words.Add(lower)
            ElseIf Regex.IsMatch(lower, "^(\d+d|ii|iii|iv|[a-z]&[a-z]|\d+k)$") Then
                words.Add(word.ToUpperInvariant())
            Else
                words.Add(Char.ToUpperInvariant(lower(0)) & lower.Substring(1))
            End If
        Next
        Dim tidied As String = String.Join(" ", words)
        Return If(rest = "", tidied, tidied & " " & rest)
    End Function

    Private Shared Function SafeFileName(name As String) As String
        Dim safe As New System.Text.StringBuilder()
        For Each c As Char In name
            safe.Append(If(Path.GetInvalidFileNameChars().Contains(c), "-"c, c))
        Next
        Dim result As String = safe.ToString().Trim().TrimEnd("."c)
        Return If(result = "", "Untitled", result)
    End Function

    ' Games are UEF files on every system. On the Atom they can also be ATM files,
    ' which AtoMMC and Atom collections often keep with no extension at all; one of
    ' those is only taken as a game if its ATM header gives its exact length.
    Private Function IsGameFile(filePath As String) As Boolean
        Dim ext As String = Path.GetExtension(filePath).ToLowerInvariant()
        If ext = ".uef" Then Return True
        If _currentSystem <> "Atom" Then Return False
        If ext = ".atm" Then Return True
        Return ext = "" AndAlso IsAtmFile(filePath)
    End Function

    Private Shared Function IsAtmFile(filePath As String) As Boolean
        Try
            Dim length As Long = New FileInfo(filePath).Length
            If length < 22 OrElse length > 22 + 65535 Then Return False
            Dim header(21) As Byte
            Using stream As FileStream = File.OpenRead(filePath)
                If stream.Read(header, 0, 22) < 22 Then Return False
            End Using
            Return length = 22 + (header(20) Or (CInt(header(21)) << 8))
        Catch ex As Exception
            Return False
        End Try
    End Function

    Private Sub ApplyGameFilter()
        ListBox1.BeginUpdate()
        ListBox1.Items.Clear()
        Dim shown = _allGames.Where(Function(game) InCurrentView(game))
        If Not String.IsNullOrWhiteSpace(_currentSearchTerm) Then
            Dim searchTerms = _currentSearchTerm.ToLowerInvariant().Split({" "c}, StringSplitOptions.RemoveEmptyEntries)
            shown = shown.Where(Function(game)
                                    Dim searchText As String = SearchTextFor(game)
                                    Return searchTerms.All(Function(term) searchText.Contains(term))
                                End Function)
        End If
        ListBox1.Items.AddRange(shown.ToArray())
        If ListBox1.Items.Count > 0 Then ListBox1.SelectedIndex = 0
        ListBox1.EndUpdate()
        If ListBox1.Items.Count = 0 Then ShowNoGame()
        Me.Text = SystemTitle()
    End Sub

    ' Refilters the list (a game may have left the view) and picks the same games again
    Private Sub ApplyGameFilterKeeping(picked As List(Of String))
        ApplyGameFilter()
        If picked.Count = 0 Then Return
        ListBox1.ClearSelected()
        For Each game In picked
            Dim index As Integer = ListBox1.Items.IndexOf(game)
            If index >= 0 Then
                If ListBox1.SelectionMode = SelectionMode.One Then
                    ListBox1.SelectedIndex = index
                    Exit For
                End If
                ListBox1.SetSelected(index, True)
            End If
        Next
        If ListBox1.SelectedIndex < 0 AndAlso ListBox1.Items.Count > 0 Then ListBox1.SelectedIndex = 0
    End Sub

    Private Function SelectedGames() As List(Of String)
        Return ListBox1.SelectedItems.Cast(Of Object)().Select(Function(item) item.ToString()).ToList()
    End Function

    Private Sub SearchBox_TextChanged(sender As Object, e As EventArgs) Handles SearchBox.TextChanged
        Dim newSearchTerm = SearchBox.Text.Trim().ToLower()
        If newSearchTerm <> _currentSearchTerm Then
            _currentSearchTerm = newSearchTerm
            ApplyGameFilter()
        End If
    End Sub

    Private Sub SetFavourites(games As List(Of String), isFavourite As Boolean)
        For Each game In games
            If isFavourite Then _favourites.Add(game) Else _favourites.Remove(game)
        Next
        SaveFavourites()
        If _viewCombo IsNot Nothing AndAlso TypeOf _viewCombo.SelectedItem Is String AndAlso _viewCombo.SelectedItem.ToString() = VIEW_FAVOURITES Then
            ApplyGameFilter()
        Else
            ListBox1.Invalidate()
        End If
    End Sub

    ' ===== THE INFO BOX =====
    ' Shows the game's info file: the details that have something in them, one per
    ' line, then the description in paragraphs, then where it came from. The first
    ' line is left empty for the Manual button. In Edit Mode the text can be changed;
    ' it is saved when the box loses focus or another game is picked.

    Private Const NO_INFO_YET As String = "No information yet. In Edit Mode, use Download Game Info, or type your own here."
    Private _shownTextGame As String = ""
    Private Shared ReadOnly _detailLine As New Regex("^\s*[A-Za-z][A-Za-z ]{0,24}:")

    Private Shared Function FormatInfoForDisplay(fileText As String) As String
        Dim lines = fileText.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(vbLf(0))
        Dim details As New List(Of String)
        Dim body As New List(Of String)
        Dim sources As New List(Of String)
        Dim inAbout As Boolean = False
        For Each rawLine In lines
            Dim line As String = rawLine.TrimEnd()
            If Not inAbout Then
                If line.StartsWith("About:", StringComparison.OrdinalIgnoreCase) Then
                    inAbout = True
                    Dim rest As String = line.Substring(6).Trim()
                    If rest <> "" Then body.Add(rest)
                ElseIf _detailLine.IsMatch(line) Then
                    If line.Substring(line.IndexOf(":"c) + 1).Trim() <> "" Then details.Add(line.Trim())
                ElseIf line.Trim() <> "" Then
                    body.Add(line)
                End If
            ElseIf line.StartsWith("Source:", StringComparison.OrdinalIgnoreCase) Then
                sources.Add(line.Trim())
            Else
                body.Add(line)
            End If
        Next
        Dim parts As New List(Of String)
        If details.Count > 0 Then parts.Add(String.Join(Environment.NewLine, details))
        Dim paragraphs = SplitIntoParagraphs(String.Join(vbLf, body))
        If paragraphs.Count > 0 Then parts.Add(String.Join(Environment.NewLine & Environment.NewLine, paragraphs))
        If sources.Count > 0 Then parts.Add(String.Join(Environment.NewLine, sources))
        Return String.Join(Environment.NewLine & Environment.NewLine, parts)
    End Function

    ' Paragraphs as written, and a long one split every few sentences
    Private Shared Function SplitIntoParagraphs(fullText As String) As List(Of String)
        Dim result As New List(Of String)
        For Each paragraph In Regex.Split(fullText.Trim(), "\n\s*\n")
            Dim tidy As String = paragraph.Trim()
            If tidy = "" Then Continue For
            If tidy.Length <= 400 OrElse tidy.Contains(vbLf) Then
                result.Add(tidy.Replace(vbLf, Environment.NewLine))
                Continue For
            End If
            Dim sentences = Regex.Split(tidy, "(?<=[.!?])\s+(?=[A-Z0-9""'(])")
            Dim current As New System.Text.StringBuilder()
            Dim count As Integer = 0
            For Each sentence In sentences
                If current.Length > 0 Then current.Append(" ")
                current.Append(sentence.Trim())
                count += 1
                If count >= 3 AndAlso current.Length >= 250 Then
                    result.Add(current.ToString())
                    current.Clear()
                    count = 0
                End If
            Next
            If current.Length > 0 Then result.Add(current.ToString())
        Next
        Return result
    End Function

    ' What is shown, back in the file's layout: details, then About: and the description
    Private Shared Function InfoTextForSaving(shown As String) As String
        Dim lines = shown.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(vbLf(0)).ToList()
        Dim index As Integer = 0
        While index < lines.Count AndAlso lines(index).Trim() = ""
            index += 1
        End While
        Dim details As New List(Of String)
        While index < lines.Count AndAlso lines(index).Trim() <> "" AndAlso _detailLine.IsMatch(lines(index)) AndAlso
              Not lines(index).TrimStart().StartsWith("About:", StringComparison.OrdinalIgnoreCase)
            details.Add(lines(index).Trim())
            index += 1
        End While
        Dim body As New List(Of String)
        Dim sources As New List(Of String)
        For Each line In lines.Skip(index)
            If line.TrimStart().StartsWith("Source:", StringComparison.OrdinalIgnoreCase) Then
                sources.Add(line.Trim())
            ElseIf line.TrimStart().StartsWith("About:", StringComparison.OrdinalIgnoreCase) Then
                Dim rest As String = line.TrimStart().Substring(6).Trim()
                If rest <> "" Then body.Add(rest)
            Else
                body.Add(line.TrimEnd())
            End If
        Next
        Dim result As New List(Of String)(details)
        result.Add("")
        result.Add("About:")
        result.Add(String.Join(vbLf, body).Trim())
        If sources.Count > 0 Then
            result.Add("")
            result.AddRange(sources)
        End If
        Return String.Join(vbLf, result).TrimEnd()
    End Function

    Private Sub SaveShownText()
        If Not _editModeEnabled OrElse Not RichTextBox1.Modified OrElse _shownTextGame = "" Then Return
        RichTextBox1.Modified = False
        Dim shown As String = RichTextBox1.Text.Trim()
        If shown = "" OrElse shown = NO_INFO_YET Then Return
        Try
            Dim infoPath As String = InfoPathFor(_shownTextGame)
            Directory.CreateDirectory(Path.GetDirectoryName(infoPath))
            Dim saving As String = InfoTextForSaving(shown)
            File.WriteAllText(infoPath, saving.Replace(vbLf, vbCrLf) & vbCrLf)
        Catch ex As Exception
            MessageBox.Show($"Could not save the info: {ex.Message}", "Save", MessageBoxButtons.OK, MessageBoxIcon.Error)
            Return
        End Try
        RefreshDetails()
    End Sub

    ' Re-reads the info details and redraws the list
    Private Sub RefreshDetails()
        LoadGameDetails()
        RefreshViewChoices()
        ListBox1.Invalidate()
    End Sub

    ' Edit Mode: sets lines such as "Year: 1986" in a game's info file, making the file
    ' if there is none. A value of Nothing leaves its line alone.
    Private Sub WriteInfoFields(game As String, fields As Dictionary(Of String, String))
        Dim infoPath As String = InfoPathFor(game)
        Directory.CreateDirectory(Path.GetDirectoryName(infoPath))
        Dim lines As New List(Of String)
        If File.Exists(infoPath) Then
            lines.AddRange(File.ReadAllLines(infoPath))
        Else
            lines.AddRange({$"Title: {DisplayName(game)}", $"System: {_systemNames(_currentSystem)}", "Publisher: ", "Developer: ",
                            "Year: ", "Genre: ", "Players: ", "", "About:", ""})
        End If

        For Each pair In fields
            If pair.Value Is Nothing Then Continue For
            Dim aboutLine As Integer = lines.FindIndex(Function(l) l.StartsWith("About:", StringComparison.OrdinalIgnoreCase))
            If aboutLine < 0 Then aboutLine = lines.Count
            Dim field As String = pair.Key
            Dim matches As List(Of Integer) = Enumerable.Range(0, aboutLine).Where(Function(i) IsInfoLine(lines(i), field)).ToList()
            For position As Integer = matches.Count - 1 To 1 Step -1
                lines.RemoveAt(matches(position))
            Next
            If matches.Count > 0 Then
                lines(matches(0)) = (field & ": " & pair.Value).TrimEnd()
            ElseIf pair.Value <> "" Then
                Dim lastDetail As Integer = -1
                For index As Integer = 0 To aboutLine - 1
                    If _detailLine.IsMatch(lines(index)) Then lastDetail = index
                Next
                lines.Insert(If(lastDetail >= 0, lastDetail + 1, aboutLine), field & ": " & pair.Value)
            End If
        Next
        File.WriteAllLines(infoPath, lines)
    End Sub

    Private Shared Function IsInfoLine(line As String, field As String) As Boolean
        Dim colon As Integer = line.IndexOf(":"c)
        Return colon > 0 AndAlso String.Equals(line.Substring(0, colon).Trim(), field, StringComparison.OrdinalIgnoreCase)
    End Function

    Private Function InfoValue(game As String, field As String) As String
        Try
            Dim infoPath As String = InfoPathFor(game)
            If Not File.Exists(infoPath) Then Return ""
            For Each line In File.ReadLines(infoPath)
                If line.StartsWith("About:", StringComparison.OrdinalIgnoreCase) Then Exit For
                If IsInfoLine(line, field) Then Return line.Substring(line.IndexOf(":"c) + 1).Trim()
            Next
        Catch ex As IOException
            Debug.WriteLine($"Could not read the info for {game}: {ex.Message}")
        End Try
        Return ""
    End Function

    ' Info with an empty year, publisher or genre
    Private Function HasGaps(game As String) As Boolean
        Dim details As GameDetails = DetailsFor(game)
        Return details.Year = "" OrElse details.Publisher = "" OrElse details.Genre.Trim() = ""
    End Function

    Private Function HasPicture(game As String) As Boolean
        Return _allowedImageExtensions.Any(Function(ext) File.Exists(Path.Combine(ImageFolder, game & ext)))
    End Function

    ' ===== SHOWING A GAME =====

    Private Sub ShowNoGame()
        ReleaseImageResources()
        _shownTextGame = ""
        RichTextBox1.Text = ""
        RichTextBox1.Modified = False
        ShowManuals("")
        If _tapeInfoLabel IsNot Nothing AndAlso Not IsTapePlaying() Then _tapeInfoLabel.Text = ""
    End Sub

    Private Sub LoadGameAssets(game As String)
        ' Picture
        Dim imagePath = _allowedImageExtensions.Select(Function(ext) Path.Combine(ImageFolder, game & ext)).
            FirstOrDefault(Function(candidate) File.Exists(candidate))
        Try
            ReleaseImageResources()
            If imagePath IsNot Nothing Then
                Using ms As New MemoryStream(File.ReadAllBytes(imagePath)), original As Image = Image.FromStream(ms)
                    PictureBox1.Image = New Bitmap(original)
                End Using
                _currentImagePath = imagePath
                PictureBox1.SizeMode = PictureBoxSizeMode.Zoom
            Else
                PictureBox1.Image = Nothing
                PictureBox1.SizeMode = PictureBoxSizeMode.Normal
            End If
        Catch ex As Exception
            PictureBox1.Image = Nothing
            PictureBox1.SizeMode = PictureBoxSizeMode.Normal
        End Try

        ' Info, with the first line kept clear for the Manual button
        Dim shownInfo As String = NO_INFO_YET
        Try
            Dim infoPath As String = InfoPathFor(game)
            Dim archived As AtomArchiveEntry = Nothing
            If File.Exists(infoPath) Then
                Dim formatted As String = FormatInfoForDisplay(File.ReadAllText(infoPath))
                If formatted.Trim() <> "" Then shownInfo = formatted
            ElseIf _archiveEntries.TryGetValue(game, archived) Then
                shownInfo = FormatInfoForDisplay(archived.InfoText())
            End If
        Catch ex As Exception
            shownInfo = "Unable to read the info: " & ex.Message
        End Try
        RichTextBox1.Text = Environment.NewLine & shownInfo
        RichTextBox1.Modified = False
        _shownTextGame = game

        ShowManuals(game)
        ShowTapeSummary(game)
    End Sub

    Private Sub ListBox1_SelectedIndexChanged(sender As Object, e As EventArgs) Handles ListBox1.SelectedIndexChanged
        If ListBox1.SelectedIndex = -1 Then Exit Sub
        Dim selectedGame As String = ListBox1.SelectedItem.ToString()
        If selectedGame = _lastSelectedGame Then Exit Sub
        SaveShownText()

        If tapeCounterTimer.Enabled Then tapeCounterTimer.Stop()
        StartScrollingText(DisplayName(selectedGame))
        ResetBlockLabels()
        RunDeleteTempFiles()
        LoadGameAssets(selectedGame)
        _lastSelectedGame = selectedGame
        UpdateFastLoadCombo()
        If uefPlayProcess IsNot Nothing AndAlso Not uefPlayProcess.HasExited Then tapeCounterTimer.Start()
    End Sub

    ' ===== TAPE DETAILS BEFORE PLAY =====
    ' The UEF is read here to count its data blocks and add up how long it plays,
    ' the same way uefplay.py makes the sound (44,100 samples a second).

    Private Class TapeSummary
        Public Blocks As Integer
        Public Seconds As Double
        Public AtomName As String = ""      ' the name to type on the Atom, when known
        Public FastNote As String = ""      ' how Atom fast load applies to this tape
        Public AtomCommand As String = ""   ' what to type on the Atom to load it
    End Class

    Private ReadOnly _tapeSummaries As New Dictionary(Of String, TapeSummary)(StringComparer.OrdinalIgnoreCase)
    Private Const SAMPLE_RATE As Double = 44100
    Private Const SAMPLES_PER_BIT As Integer = 36            ' int(44100 / 1200), as uefplay.py
    Private Const SAMPLES_PER_CARRIER_CYCLE As Integer = 18  ' int(44100 / 2400)

    ' The same timings as uefplay.py's Atom tapes (300 baud, 11 bits a byte)
    Private Const ATOM_SAMPLES_PER_BIT As Integer = 147
    Private Const ATOM_BYTE_SAMPLES As Integer = 11 * ATOM_SAMPLES_PER_BIT

    Private Shared Function AtomTapeName(name As String) As String
        Dim clean As New System.Text.StringBuilder()
        For Each c As Char In name.ToUpperInvariant()
            If AscW(c) >= 32 AndAlso AscW(c) < 127 AndAlso c <> """"c Then clean.Append(c)
        Next
        Dim tidy As String = clean.ToString().Trim()
        If tidy = "" Then tidy = "FILE"
        Return If(tidy.Length > 13, tidy.Substring(0, 13), tidy)
    End Function

    ' If the bytes from start are an Atom BASIC program, the length up to and including
    ' its end mark (&0D then a byte of &80 or more), else -1. Machine code often follows.
    Private Shared Function AtomBasicEnd(bytes As Byte(), start As Integer, length As Integer) As Integer
        If length < 2 OrElse bytes(start) <> 13 Then Return -1
        Dim at As Integer = 0
        While at + 1 < length
            If bytes(start + at) <> 13 Then Return -1
            If (bytes(start + at + 1) And &H80) <> 0 Then Return at + 2
            If at + 3 >= length Then Return -1
            Dim nextReturn As Integer = Array.IndexOf(bytes, CByte(13), start + at + 3, length - at - 3)
            If nextReturn < 0 Then Return -1
            at = nextReturn - start
        End While
        Return -1
    End Function

    ' How to load a file on the Atom. BASIC programs need LOAD then RUN: *RUN starts
    ' them without setting TOP, so many stop with errors. Machine code uses *RUN.
    ' A file with data in front of its BASIC (it loads below #2900) must keep its own
    ' address, so it is *LOADed, then END sets TOP before RUN.
    Private Shared Function AtomCommandFor(name As String, isBasic As Boolean, run As Integer, Optional basicInside As Boolean = False) As String
        If basicInside Then Return $"*LOAD""{name}"", then END, then RUN"
        If isBasic OrElse (run >= &HC000 AndAlso run < &HD000) Then Return $"LOAD""{name}"" then RUN"
        Return $"*RUN""{name}"""
    End Function

    Private Const TEXT_START As Integer = &H2900

    ' The text start and TOP of the BASIC program in an ATM file (data from offset 22),
    ' or Nothing: the file starts with one, or covers #2900 and one starts there
    Private Shared Function AtomBasicProgram(bytes As Byte(), load As Integer, length As Integer) As Integer()
        Dim atStart As Integer = AtomBasicEnd(bytes, 22, length)
        If atStart > 0 AndAlso (load And &HFF) = 0 Then Return {load, load + atStart}
        If load < TEXT_START AndAlso TEXT_START < load + length Then
            Dim offset As Integer = TEXT_START - load
            Dim inside As Integer = AtomBasicEnd(bytes, 22 + offset, length - offset)
            If inside > 0 Then Return {TEXT_START, TEXT_START + inside}
        End If
        Return Nothing
    End Function

    ' An ATM file played as an Atom tape: a lead tone, header, gap and data for each block
    Private Shared Function ReadAtmSummary(gameFile As String, bytes As Byte()) As TapeSummary
        If bytes.Length < 22 Then Return Nothing
        Dim length As Integer = bytes(20) Or (CInt(bytes(21)) << 8)
        If bytes.Length < 22 + length Then Return Nothing
        Dim nameEnd As Integer = Array.IndexOf(bytes, CByte(0), 0, 16)
        Dim name As String = System.Text.Encoding.Latin1.GetString(bytes, 0, If(nameEnd < 0, 16, nameEnd))
        If name.Trim() = "" Then name = Path.GetFileNameWithoutExtension(gameFile)
        Dim summary As New TapeSummary() With {.AtomName = AtomTapeName(name)}
        Dim run As Integer = bytes(18) Or (CInt(bytes(19)) << 8)
        Dim fileLoad As Integer = bytes(16) Or (CInt(bytes(17)) << 8)
        Dim program As Integer() = AtomBasicProgram(bytes, fileLoad, length)
        summary.AtomCommand = AtomCommandFor(summary.AtomName, program IsNot Nothing, run,
                                             program IsNot Nothing AndAlso program(0) <> fileLoad)
        summary.Blocks = Math.Max(1, (length + 255) \ 256)
        Dim samples As Double = SAMPLE_RATE * 0.5
        For block As Integer = 0 To summary.Blocks - 1
            Dim dataBytes As Integer = Math.Min(256, length - block * 256)
            Dim leaderBits As Integer = If(block = 0, 1200, 600)
            samples += (leaderBits + 150) * ATOM_SAMPLES_PER_BIT
            samples += (4 + summary.AtomName.Length + 1 + 8 + dataBytes + 1) * ATOM_BYTE_SAMPLES
        Next
        samples += 300 * ATOM_SAMPLES_PER_BIT + SAMPLE_RATE
        summary.Seconds = samples / SAMPLE_RATE
        Return summary
    End Function

    ' Atom fast load, as uefplay.py makes it: (short, long) whole cycles in samples
    Private Shared ReadOnly FAST_CYCLES As Integer(,) = {{0, 0}, {18, 36}, {12, 24}, {10, 20}}
    ' The loader's size: one file, plus a few bytes for each further part, and more for BASIC
    Private Const FAST_LOADER_BYTES As Integer = 190        ' for machine code, one file
    Private Const FAST_LOADER_PART_BYTES As Integer = 23    ' each further file of a game in parts
    Private Const FAST_LOADER_BASIC_EXTRA As Integer = 36   ' for BASIC: it also sets TOP and types RUN
    Private Shared ReadOnly FAST_BASES As Integer() = {&H2800, &H9600}

    ' Where the loader can go clear of every file, or -1
    Private Shared Function FastLoaderBase(segments As List(Of Integer()), size As Integer) As Integer
        For Each base In FAST_BASES
            If segments.All(Function(s) base + size <= s(0) OrElse base >= s(0) + s(1)) Then Return base
        Next
        Return -1
    End Function

    Private Shared Function BitsSet(value As Integer) As Integer
        Dim count As Integer = 0
        For i As Integer = 0 To 7
            If ((value >> i) And 1) = 1 Then count += 1
        Next
        Return count
    End Function

    ' An ATM file sent with the fast loader: the loader at normal speed, then each block fast
    Private Shared Function ReadAtmFastSummary(normal As TapeSummary, bytes As Byte(), level As Integer) As TapeSummary
        Return AtmFastSummary(normal, New List(Of Byte()) From {bytes}, level)
    End Function

    ' One or more ATM files (a game in parts) as one fast-load tape, as uefplay.py makes it:
    ' the loader at normal speed, then every file's blocks fast, then the game starts
    Private Shared Function AtmFastSummary(normal As TapeSummary, files As List(Of Byte()), level As Integer) As TapeSummary
        Dim segments As New List(Of Integer())
        Dim fastBlocks As Integer = 0
        For Each bytes In files
            Dim load As Integer = bytes(16) Or (CInt(bytes(17)) << 8)
            Dim length As Integer = bytes(20) Or (CInt(bytes(21)) << 8)
            If length = 0 Then
                normal.FastNote = " (fast load: a part is empty, so normal speed)"
                Return normal
            End If
            segments.Add({load, length})
            fastBlocks += (length + 255) \ 256
        Next
        Dim last As Byte() = files(files.Count - 1)
        Dim lastLoad As Integer = last(16) Or (CInt(last(17)) << 8)
        Dim lastLength As Integer = last(20) Or (CInt(last(21)) << 8)
        Dim loaderBytes As Integer = FAST_LOADER_BYTES + FAST_LOADER_PART_BYTES * (files.Count - 1) +
                                     If(AtomBasicProgram(last, lastLoad, lastLength) IsNot Nothing, FAST_LOADER_BASIC_EXTRA, 0)
        If fastBlocks > 255 OrElse FastLoaderBase(segments, loaderBytes) < 0 Then
            normal.FastNote = " (fast load: no room for the loader, so normal speed)"
            Return normal
        End If
        Dim shortCycle As Integer = FAST_CYCLES(level, 0), longCycle As Integer = FAST_CYCLES(level, 1)
        ' Fast load always starts with *RUN: the loader then starts BASIC programs properly
        Dim summary As New TapeSummary() With {.AtomName = normal.AtomName, .FastNote = $" (fast load: {FAST_LEVEL_NAMES(level)})",
                                               .AtomCommand = $"*RUN""{normal.AtomName}"""}
        Dim loaderBlocks As Integer = (loaderBytes + 255) \ 256
        summary.Blocks = loaderBlocks + fastBlocks
        Dim samples As Double = SAMPLE_RATE * 0.5
        For block As Integer = 0 To loaderBlocks - 1
            samples += (If(block = 0, 1200, 600) + 150) * ATOM_SAMPLES_PER_BIT
            samples += (4 + summary.AtomName.Length + 1 + 8 + Math.Min(256, loaderBytes - block * 256) + 1) * ATOM_BYTE_SAMPLES
        Next
        Dim number As Integer = 0
        For Each bytes In files
            Dim length As Integer = bytes(20) Or (CInt(bytes(21)) << 8)
            For block As Integer = 0 To (length + 255) \ 256 - 1
                Dim lead As Integer = CInt(Math.Floor(If(number = 0, 0.4, 0.1) * SAMPLE_RATE / shortCycle))
                samples += (lead + 8) * shortCycle + 3 * longCycle
                Dim sum As Integer = number
                Dim count As Integer = Math.Min(256, length - block * 256)
                Dim ones As Integer = BitsSet(number And &HFF)
                For i As Integer = 0 To count - 1
                    Dim value As Integer = bytes(22 + block * 256 + i)
                    sum += value
                    ones += BitsSet(value)
                Next
                ones += BitsSet(sum And &HFF)
                Dim bits As Integer = (count + 2) * 8
                samples += ones * longCycle + (bits - ones) * shortCycle
                number += 1
            Next
        Next
        samples += SAMPLE_RATE
        summary.Seconds = samples / SAMPLE_RATE
        Return summary
    End Function

    Private Shared Function ReadTapeSummary(gameFile As String, Optional atom As Boolean = False, Optional fastLevel As Integer = 0) As TapeSummary
        Dim bytes As Byte() = File.ReadAllBytes(gameFile)
        If bytes.Length >= 2 AndAlso bytes(0) = &H1F AndAlso bytes(1) = &H8B Then
            Using packed As New MemoryStream(bytes), unpacker As New GZipStream(packed, CompressionMode.Decompress), unpacked As New MemoryStream()
                unpacker.CopyTo(unpacked)
                bytes = unpacked.ToArray()
            End Using
        End If
        If bytes.Length < 12 OrElse System.Text.Encoding.ASCII.GetString(bytes, 0, 9) <> "UEF File!" Then
            If Not atom Then Return Nothing
            Dim normal As TapeSummary = ReadAtmSummary(gameFile, bytes)
            If normal Is Nothing OrElse fastLevel = 0 Then Return normal
            Return ReadAtmFastSummary(normal, bytes, fastLevel)
        End If

        Dim summary As New TapeSummary()
        Dim samples As Double = 0
        Dim position As Long = 12
        ' Atom tapes play at 300 baud with two stop bits unless the tape says otherwise
        Dim bitSamples As Integer = If(atom, ATOM_SAMPLES_PER_BIT, SAMPLES_PER_BIT)
        Dim bitsPerByte As Integer = If(atom, 11, 10)
        Dim carrierCycle As Double = If(atom, SAMPLE_RATE / 2400.0, SAMPLES_PER_CARRIER_CYCLE)
        While position + 6 <= bytes.Length
            Dim chunkId As Integer = BitConverter.ToUInt16(bytes, CInt(position))
            Dim chunkLength As Long = BitConverter.ToUInt32(bytes, CInt(position) + 2)
            Dim dataAt As Integer = CInt(position) + 6
            Dim available As Long = Math.Min(chunkLength, bytes.Length - dataAt)
            Select Case chunkId
                Case &H100
                    summary.Blocks += 1
                    samples += available * bitsPerByte * bitSamples
                    ' An Atom block starts "****NAME" and a carriage return
                    If atom AndAlso summary.AtomName = "" AndAlso available > 5 AndAlso bytes(dataAt) = &H2A Then
                        Dim nameStart As Integer = dataAt
                        While nameStart < dataAt + 4 AndAlso bytes(nameStart) = &H2A
                            nameStart += 1
                        End While
                        Dim nameEnd As Integer = Array.IndexOf(bytes, CByte(13), nameStart, CInt(Math.Min(14, dataAt + available - nameStart)))
                        If nameEnd > nameStart Then
                            summary.AtomName = System.Text.Encoding.ASCII.GetString(bytes, nameStart, nameEnd - nameStart)
                            ' after the name: flag, block number, length, run address, load address, data
                            If nameEnd + 9 < dataAt + available Then
                                Dim run As Integer = (CInt(bytes(nameEnd + 5)) << 8) Or bytes(nameEnd + 6)
                                summary.AtomCommand = AtomCommandFor(summary.AtomName, bytes(nameEnd + 9) = 13, run)
                            Else
                                summary.AtomCommand = $"*RUN""{summary.AtomName}"""
                            End If
                        End If
                    End If
                Case &H104
                    summary.Blocks += 1
                Case &H110
                    If available >= 2 Then samples += BitConverter.ToUInt16(bytes, dataAt) * carrierCycle
                Case &H111
                    If available >= 4 Then
                        samples += (CInt(BitConverter.ToUInt16(bytes, dataAt)) + BitConverter.ToUInt16(bytes, dataAt + 2)) * carrierCycle
                        samples += bitsPerByte * bitSamples
                    End If
                Case &H117
                    If atom AndAlso available >= 2 Then
                        Dim baud As Integer = BitConverter.ToUInt16(bytes, dataAt)
                        If baud > 0 Then bitSamples = CInt(Math.Round(SAMPLE_RATE / baud))
                    End If
                Case &H112
                    If available >= 2 Then samples += Math.Floor(SAMPLE_RATE * BitConverter.ToUInt16(bytes, dataAt) / 1000.0)
                Case &H114
                    If available >= 3 Then samples += (bytes(dataAt) Or (CInt(bytes(dataAt + 1)) << 8) Or (CInt(bytes(dataAt + 2)) << 16)) * carrierCycle
                Case &H116
                    If available >= 4 Then
                        Dim gap As Single = BitConverter.ToSingle(bytes, dataAt)
                        If Single.IsFinite(gap) AndAlso gap > 0 Then samples += Math.Floor(SAMPLE_RATE * gap)
                    End If
            End Select
            position = dataAt + chunkLength
        End While
        summary.Seconds = samples / SAMPLE_RATE
        If atom AndAlso fastLevel > 0 Then summary.FastNote = " (fast load needs an .atm file, so normal speed)"
        Return summary
    End Function

    ' An archive title's tape: each of its files in turn, with the commands from its menu
    Private Function ArchiveTapeSummary(entry As AtomArchiveEntry, level As Integer) As TapeSummary
        Dim useFast As Integer = If(entry.FastOk, level, 0)
        Dim total As New TapeSummary() With {.AtomName = entry.TapeNames(0), .AtomCommand = entry.CommandText}
        ' A game in parts goes on one fast tape: the loader takes every part, then starts it
        If useFast > 0 AndAlso entry.Files.Count > 1 Then
            Dim normal As New TapeSummary() With {.AtomName = entry.TapeNames(0)}
            Dim allBytes As New List(Of Byte())
            For Each part In entry.Files
                Dim bytes As Byte() = File.ReadAllBytes(part)
                If bytes.Length < 22 Then Return Nothing
                allBytes.Add(bytes)
            Next
            Dim fast As TapeSummary = AtmFastSummary(normal, allBytes, useFast)
            If fast.FastNote.StartsWith(" (fast load: " & FAST_LEVEL_NAMES(useFast)) Then
                fast.FastNote = $" (fast load: {FAST_LEVEL_NAMES(useFast)}, all {entry.Files.Count} parts in one go)"
                fast.AtomCommand = If(entry.TextPage >= 0, $"?18=#{entry.TextPage:X2}, then ", "") & $"*RUN""{entry.TapeNames(0)}"""
                Return fast
            End If
            useFast = 0
        End If
        For index As Integer = 0 To entry.Files.Count - 1
            Dim part As TapeSummary = ReadTapeSummary(entry.Files(index), True, If(index = 0, useFast, 0))
            If part Is Nothing Then Return Nothing
            total.Blocks += part.Blocks
            total.Seconds += part.Seconds
            If index = 0 Then total.FastNote = part.FastNote
        Next
        If useFast > 0 AndAlso total.FastNote.StartsWith(" (fast load: " & FAST_LEVEL_NAMES(useFast)) Then
            ' The fast loader starts the game itself, BASIC or machine code
            total.AtomCommand = If(entry.TextPage >= 0, $"?18=#{entry.TextPage:X2}, then ", "") & $"*RUN""{entry.TapeNames(0)}"""
        ElseIf level > 0 Then
            total.FastNote = If(entry.FastOk, If(total.FastNote = "", " (fast load: no room for the loader, so normal speed)", total.FastNote),
                                If(entry.Files.Count > 1, " (fast load: this game's parts need typing in between, so normal speed)",
                                   " (fast load: not for this game, so normal speed)"))
        End If
        If entry.Files.Count > 1 Then total.AtomCommand &= ". The tape stops before each part for the next command"
        If entry.Messages.Count > 0 Then total.AtomCommand &= ". " & String.Join(". ", entry.Messages)
        Return total
    End Function

    Private Function TapeSummaryFor(game As String) As TapeSummary
        Dim archived As AtomArchiveEntry = Nothing
        If _archiveEntries.TryGetValue(game, archived) Then
            Dim archiveKey As String = $"archive|{archived.Number}|{FastLevelFor(game)}"
            Dim known As TapeSummary = Nothing
            If _tapeSummaries.TryGetValue(archiveKey, known) Then Return known
            Try
                known = ArchiveTapeSummary(archived, FastLevelFor(game))
            Catch ex As Exception
                Debug.WriteLine($"Could not read {archived.Title}: {ex.Message}")
                known = Nothing
            End Try
            _tapeSummaries(archiveKey) = known
            Return known
        End If
        Dim gameFile As String = Nothing
        If Not _gameFiles.TryGetValue(game, gameFile) Then Return Nothing
        Dim key As String
        Dim summary As TapeSummary = Nothing
        Try
            key = gameFile & "|" & File.GetLastWriteTimeUtc(gameFile).Ticks.ToString() & "|" & FastLevelFor(game).ToString()
        Catch ex As Exception
            Return Nothing
        End Try
        If _tapeSummaries.TryGetValue(key, summary) Then Return summary
        Try
            summary = ReadTapeSummary(gameFile, _currentSystem = "Atom", FastLevelFor(game))
        Catch ex As Exception
            Debug.WriteLine($"Could not read {gameFile}: {ex.Message}")
            summary = Nothing
        End Try
        _tapeSummaries(key) = summary
        Return summary
    End Function

    Private Shared Function FormatDuration(seconds As Double) As String
        Dim whole As Integer = CInt(Math.Round(seconds))
        If whole < 60 Then Return $"{whole} s"
        Return $"{whole \ 60} min {whole Mod 60:00} s"
    End Function

    Private Sub ShowTapeSummary(game As String)
        If _tapeInfoLabel Is Nothing OrElse IsTapePlaying() Then Return
        Dim summary As TapeSummary = TapeSummaryFor(game)
        If summary Is Nothing Then
            _tapeInfoLabel.Text = "Tape: could not be read"
        Else
            _tapeInfoLabel.Text = $"Tape: {summary.Blocks} block{If(summary.Blocks = 1, "", "s")}, about {FormatDuration(summary.Seconds)} to load{summary.FastNote}" &
                If(summary.AtomCommand <> "", $". On the Atom type {summary.AtomCommand}", "")
        End If
    End Sub

    ' ===== MANUALS =====
    ' A game's manuals are "Game.pdf" and tagged ones such as "Game (Part 2).txt" in
    ' the Manuals folder. The Manual button sits in the top right of the info box.

    Private Sub InitializeManualButton()
        _manualButton = New Button() With {.Text = "Manual", .AutoSize = True, .Enabled = False,
                                           .FlatStyle = FlatStyle.System, .TabStop = False}
        Dim tips As New ToolTip()
        tips.SetToolTip(_manualButton, "Open this game's manual. In Edit Mode, right-click a game and choose Add Manual to give it one.")
        AddHandler _manualButton.Click, AddressOf ManualButton_Click
        Me.Controls.Add(_manualButton)
        PlaceManualButton()
    End Sub

    Private Sub PlaceManualButton()
        If _manualButton Is Nothing Then Return
        _manualButton.Location = New Point(RichTextBox1.Right - _manualButton.Width - SystemInformation.VerticalScrollBarWidth - 4,
                                           RichTextBox1.Top + 3)
        _manualButton.BringToFront()
    End Sub

    Private Function ManualFilesFor(game As String) As List(Of String)
        Dim found As New List(Of String)
        If game = "" Then Return found
        For Each ext In _allowedManualExtensions
            Dim exact As String = Path.Combine(ManualFolder, game & ext)
            If File.Exists(exact) Then found.Add(exact)
        Next
        Try
            If Directory.Exists(ManualFolder) AndAlso game.IndexOfAny({"*"c, "?"c}) < 0 Then
                For Each tagged In Directory.EnumerateFiles(ManualFolder, game & " (*")
                    If _allowedManualExtensions.Contains(Path.GetExtension(tagged).ToLowerInvariant()) Then found.Add(tagged)
                Next
            End If
        Catch ex As Exception
            Debug.WriteLine($"Could not look for manuals: {ex.Message}")
        End Try
        Return found
    End Function

    Private Sub ShowManuals(game As String)
        _currentManuals.Clear()
        _currentManuals.AddRange(ManualFilesFor(game))
        If _manualButton IsNot Nothing Then
            _manualButton.Enabled = _currentManuals.Count > 0
            _manualButton.Text = If(_currentManuals.Count > 1, $"Manuals ({_currentManuals.Count})", "Manual")
            PlaceManualButton()
        End If
    End Sub

    Private Sub ManualButton_Click(sender As Object, e As EventArgs)
        If _currentManuals.Count = 0 Then Return
        If _currentManuals.Count = 1 Then
            OpenManual(_currentManuals(0))
            Return
        End If
        Dim pick As New ContextMenuStrip()
        For Each manualPath In _currentManuals
            Dim chosen As String = manualPath
            Dim kind As String = Path.GetExtension(chosen).TrimStart("."c).ToUpperInvariant()
            Dim item As New ToolStripMenuItem($"{kind}: {Path.GetFileName(chosen)}")
            AddHandler item.Click, Sub(s, args) OpenManual(chosen)
            pick.Items.Add(item)
        Next
        pick.Show(_manualButton, New Point(0, _manualButton.Height))
    End Sub

    ' Text and pictures open in a window of the app's own, and so do PDFs and web pages
    ' (shown by WebView2, Edge's viewer, inside the app). On a PC without WebView2 they
    ' open in the program Windows uses for that kind of file.
    Private Sub OpenManual(manualPath As String)
        If Not File.Exists(manualPath) Then
            MessageBox.Show("That manual is no longer there.", "Manual", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim ext As String = Path.GetExtension(manualPath).ToLowerInvariant()
        Dim title As String = $"Manual: {If(ListBox1.SelectedItem IsNot Nothing, DisplayName(ListBox1.SelectedItem.ToString()), Path.GetFileNameWithoutExtension(manualPath))}"
        Try
            If ext = ".txt" Then
                ShowTextManual(manualPath, title)
            ElseIf _pictureManualExtensions.Contains(ext) Then
                ShowPictureManual(manualPath, title)
            ElseIf _webManualExtensions.Contains(ext) Then
                OpenInWebView(manualPath, title)
            Else
                OpenWithWindows(manualPath)
            End If
        Catch ex As Exception
            MessageBox.Show($"Could not open the manual: {ex.Message}", "Manual", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
    End Sub

    Private Sub ShowTextManual(manualPath As String, title As String)
        Dim viewer As New Form() With {.Text = title, .Icon = Me.Icon, .Size = New Size(720, 640),
                                       .StartPosition = FormStartPosition.CenterParent, .ShowInTaskbar = True}
        Dim box As New RichTextBox() With {.Dock = DockStyle.Fill, .ReadOnly = True, .BackColor = SystemColors.Window,
                                           .Font = New Font("Consolas", 10.0F), .WordWrap = True, .DetectUrls = True,
                                           .Text = File.ReadAllText(manualPath)}
        viewer.Controls.Add(box)
        viewer.Show(Me)        ' not modal, so the game list stays usable alongside it
    End Sub

    Private Sub ShowPictureManual(manualPath As String, title As String)
        Dim picture As Image
        Using stream As New MemoryStream(File.ReadAllBytes(manualPath)), original As Image = Image.FromStream(stream)
            picture = New Bitmap(original)
        End Using
        Dim viewer As New Form() With {.Text = title, .Icon = Me.Icon, .StartPosition = FormStartPosition.CenterParent,
                                       .ShowInTaskbar = True, .BackColor = Color.Black}
        Dim screenArea As Rectangle = Screen.FromControl(Me).WorkingArea
        Dim scale As Double = Math.Min(1.0, Math.Min((screenArea.Width - 80) / picture.Width, (screenArea.Height - 80) / picture.Height))
        viewer.ClientSize = New Size(Math.Max(320, CInt(picture.Width * scale)), Math.Max(240, CInt(picture.Height * scale)))
        Dim box As New PictureBox() With {.Dock = DockStyle.Fill, .SizeMode = PictureBoxSizeMode.Zoom, .Image = picture}
        viewer.Controls.Add(box)
        AddHandler viewer.FormClosed, Sub(s, args) picture.Dispose()
        viewer.Show(Me)
    End Sub

    ' WebView2 is loaded when it is needed, so the app builds and runs without it. Its
    ' files come from the Microsoft.Web.WebView2 NuGet package (copied beside the exe),
    ' and it needs the WebView2 runtime, which Windows 10 and 11 have.
    Private Async Sub OpenInWebView(manualPath As String, title As String)
        Dim webType As Type
        Dim environmentType As Type
        Try
            Dim winForms = Reflection.Assembly.Load("Microsoft.Web.WebView2.WinForms")
            Dim core = Reflection.Assembly.Load("Microsoft.Web.WebView2.Core")
            webType = winForms.GetType("Microsoft.Web.WebView2.WinForms.WebView2", True)
            environmentType = core.GetType("Microsoft.Web.WebView2.Core.CoreWebView2Environment", True)
        Catch ex As Exception
            OpenWithWindows(manualPath)
            Return
        End Try

        Dim screenArea As Rectangle = Screen.FromControl(Me).WorkingArea
        Dim viewer As New Form() With {
            .Text = title, .Icon = Me.Icon, .StartPosition = FormStartPosition.CenterParent, .ShowInTaskbar = True,
            .Size = New Size(Math.Min(900, screenArea.Width - 40), screenArea.Height - 40)}
        Dim web As Control
        Try
            web = CType(Activator.CreateInstance(webType), Control)
        Catch ex As Exception
            viewer.Dispose()
            OpenWithWindows(manualPath)
            Return
        End Try
        web.Dock = DockStyle.Fill
        viewer.Controls.Add(web)
        viewer.Show(Me)
        Try
            Dim dataFolder As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                    "AcornGameLoader", "WebView2")
            Dim create = environmentType.GetMethods().First(Function(m) m.Name = "CreateAsync" AndAlso m.GetParameters().Length = 3)
            Dim creating As Task = CType(create.Invoke(Nothing, New Object() {Nothing, dataFolder, Nothing}), Task)
            Await creating
            Dim webEnvironment As Object = creating.GetType().GetProperty("Result").GetValue(creating)
            Dim ensure = webType.GetMethods().First(Function(m) m.Name = "EnsureCoreWebView2Async" AndAlso m.GetParameters().Length = 1)
            Await CType(ensure.Invoke(web, New Object() {webEnvironment}), Task)
            webType.GetProperty("Source").SetValue(web, New Uri(manualPath))
        Catch ex As Exception
            viewer.Close()
            OpenWithWindows(manualPath)
        End Try
    End Sub

    Private Sub OpenWithWindows(manualPath As String)
        Try
            Process.Start(New ProcessStartInfo(manualPath) With {.UseShellExecute = True})
        Catch ex As Exception
            MessageBox.Show($"There is no program on this computer set to open {Path.GetExtension(manualPath)} files." &
                            Environment.NewLine & manualPath, "Manual", MessageBoxButtons.OK, MessageBoxIcon.Information)
        End Try
    End Sub

    ' Edit Mode: copies a manual file into the Manuals folder under the game's name
    Private Sub AddManual(game As String, Optional sourceFile As String = Nothing)
        If sourceFile Is Nothing Then
            Using picker As New OpenFileDialog() With {
                .Title = $"Manual for {DisplayName(game)}",
                .Filter = "Manuals|" & String.Join(";", _allowedManualExtensions.Select(Function(x) "*" & x)) & "|All files|*.*"}
                If picker.ShowDialog(Me) <> DialogResult.OK Then Return
                sourceFile = picker.FileName
            End Using
        End If
        Dim ext As String = Path.GetExtension(sourceFile).ToLowerInvariant()
        If Not _allowedManualExtensions.Contains(ext) Then
            MessageBox.Show($"{ext} files can't be used as manuals. You can use: " & String.Join(" ", _allowedManualExtensions),
                            "Add Manual", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim target As String = Path.Combine(ManualFolder, game & ext)
        If File.Exists(target) AndAlso MessageBox.Show($"{Path.GetFileName(target)} is already there. Replace it?", "Add Manual",
                                                       MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
        Try
            SaveShownText()
            Directory.CreateDirectory(ManualFolder)
            File.Copy(sourceFile, target, True)
        Catch ex As Exception
            MessageBox.Show($"Could not add the manual: {ex.Message}", "Add Manual", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End Try
        ShowManuals(game)
    End Sub

    ' ===== EDIT MODE =====

    Private Sub ToggleEditMode(enable As Boolean)
        If Not enable Then SaveShownText()
        _editModeEnabled = enable
        ListBox1.AllowDrop = enable
        PictureBox1.AllowDrop = enable
        RichTextBox1.AllowDrop = enable
        RichTextBox1.ReadOnly = Not enable
        RichTextBox1.BackColor = SystemColors.Window
        If _downloadMenuItem IsNot Nothing Then _downloadMenuItem.Enabled = enable AndAlso Not _downloading
        If _moveInfoMenuItem IsNot Nothing Then _moveInfoMenuItem.Enabled = enable
        If _importGamesMenuItem IsNot Nothing Then _importGamesMenuItem.Enabled = enable
        If _importManualsMenuItem IsNot Nothing Then _importManualsMenuItem.Enabled = enable

        ' Shift and Ctrl pick several games in Edit Mode; outside it, one at a time
        Dim picked = SelectedGames()
        Dim wanted As SelectionMode = If(enable, SelectionMode.MultiExtended, SelectionMode.One)
        If ListBox1.SelectionMode <> wanted Then
            ListBox1.SelectionMode = wanted
            Dim keep As String = If(picked.Count > 0, picked(0), _lastSelectedGame)
            Dim index As Integer = If(keep = "", -1, ListBox1.Items.IndexOf(keep))
            If index >= 0 Then
                _lastSelectedGame = keep
                ListBox1.SelectedIndex = index
            ElseIf ListBox1.Items.Count > 0 Then
                ListBox1.SelectedIndex = 0
            End If
        End If
        UpdateEditModeMenuText()
        UpdateFastLoadCombo()
    End Sub

    Private Sub UpdateEditModeMenuText()
        If _editModeMenuItem IsNot Nothing Then
            _editModeMenuItem.Text = If(_editModeEnabled, "Editor On", "Editor Off")
        End If
    End Sub

    Private Sub EditModeToolStripMenuItem_Click(sender As Object, e As EventArgs)
        ToggleEditMode(Not _editModeEnabled)
    End Sub

    Private Sub InitializeContextMenu()
        Dim contextMenu As New ContextMenuStrip()

        Dim addFavourite As New ToolStripMenuItem("Add to Favourites")
        AddHandler addFavourite.Click, Sub(sender, e) SetFavourites(SelectedGames(), True)
        Dim removeFavourite As New ToolStripMenuItem("Remove from Favourites")
        AddHandler removeFavourite.Click, Sub(sender, e) SetFavourites(SelectedGames(), False)
        contextMenu.Items.Add(addFavourite)
        contextMenu.Items.Add(removeFavourite)

        Dim editSeparator As New ToolStripSeparator()
        contextMenu.Items.Add(editSeparator)
        Dim detailsItem As New ToolStripMenuItem("Edit Details…")
        AddHandler detailsItem.Click, Sub(sender, e) EditDetails(SelectedGames())
        contextMenu.Items.Add(detailsItem)
        Dim genreMenu As New ToolStripMenuItem("Genre")
        ' Built when it is opened, not every time the right-click menu appears
        genreMenu.DropDownItems.Add(New ToolStripMenuItem("…") With {.Enabled = False})
        AddHandler genreMenu.DropDownOpening, Sub(sender, e) FillGenreMenu(genreMenu, SelectedGames())
        contextMenu.Items.Add(genreMenu)
        ' Atom: the memory each game needs, and its fast load speed
        Dim ramMenu As New ToolStripMenuItem("RAM")
        ramMenu.DropDownItems.Add(New ToolStripMenuItem("…") With {.Enabled = False})
        AddHandler ramMenu.DropDownOpening, Sub(sender, e) FillRamMenu(ramMenu, SelectedGames())
        contextMenu.Items.Add(ramMenu)
        Dim fastMenu As New ToolStripMenuItem("Fast Load")
        fastMenu.DropDownItems.Add(New ToolStripMenuItem("…") With {.Enabled = False})
        AddHandler fastMenu.DropDownOpening, Sub(sender, e) FillFastLoadMenu(fastMenu, SelectedGames())
        contextMenu.Items.Add(fastMenu)
        ' BBC and Electron: info (and pictures) for just these games
        Dim downloadItem As New ToolStripMenuItem("Download Game Info")
        AddHandler downloadItem.Click, Sub(sender, e) DownloadGameInfo(SelectedGames())
        contextMenu.Items.Add(downloadItem)

        Dim fileSeparator As New ToolStripSeparator()
        contextMenu.Items.Add(fileSeparator)
        Dim renameItem As New ToolStripMenuItem("Rename")
        AddHandler renameItem.Click, AddressOf RenameGame
        contextMenu.Items.Add(renameItem)
        Dim addManualItem As New ToolStripMenuItem("Add Manual…")
        AddHandler addManualItem.Click, Sub(sender, e)
                                            Dim games = SelectedGames()
                                            If games.Count = 1 Then AddManual(games(0))
                                        End Sub
        contextMenu.Items.Add(addManualItem)
        Dim moveItem As New ToolStripMenuItem("Move")
        AddHandler moveItem.Click, AddressOf MoveGame
        contextMenu.Items.Add(moveItem)
        Dim deleteItem As New ToolStripMenuItem("Delete")
        AddHandler deleteItem.Click, AddressOf DeleteGame
        contextMenu.Items.Add(deleteItem)

        ' Favourites always; the editing items in Edit Mode only
        AddHandler contextMenu.Opening, Sub(sender, e)
                                            Dim games = SelectedGames()
                                            If games.Count = 0 OrElse IsTapePlaying() Then
                                                e.Cancel = True
                                                Return
                                            End If
                                            Dim several As String = If(games.Count > 1, $" ({games.Count} games)", "")
                                            addFavourite.Visible = Not games.All(Function(g) _favourites.Contains(g))
                                            removeFavourite.Visible = games.Any(Function(g) _favourites.Contains(g))
                                            addFavourite.Text = "Add to Favourites" & several
                                            removeFavourite.Text = "Remove from Favourites" & several
                                            For Each editItem As ToolStripItem In New ToolStripItem() {editSeparator, detailsItem, genreMenu, fileSeparator, renameItem, addManualItem, moveItem, deleteItem}
                                                editItem.Visible = _editModeEnabled
                                            Next
                                            ramMenu.Visible = _editModeEnabled AndAlso ShowMemoryColumn
                                            fastMenu.Visible = _editModeEnabled AndAlso _currentSystem = "Atom"
                                            downloadItem.Visible = _editModeEnabled AndAlso _currentSystem <> "Atom"
                                            downloadItem.Enabled = Not _downloading
                                            ramMenu.Text = "RAM" & several
                                            fastMenu.Text = "Fast Load" & several
                                            downloadItem.Text = "Download Game Info" & several
                                            renameItem.Enabled = games.Count = 1
                                            addManualItem.Enabled = games.Count = 1
                                            detailsItem.Text = "Edit Details…" & several
                                            genreMenu.Text = "Genre" & several
                                            moveItem.Text = "Move" & several
                                            deleteItem.Text = "Delete" & several
                                        End Sub

        ' A right-click on a game that is not picked picks it alone; on one that is,
        ' keeps the whole selection so the menu acts on all of it
        AddHandler ListBox1.MouseDown, Sub(sender, e)
                                           If e.Button <> MouseButtons.Right Then Return
                                           Dim index As Integer = ListBox1.IndexFromPoint(e.Location)
                                           If index >= 0 AndAlso Not ListBox1.GetSelected(index) Then
                                               ListBox1.ClearSelected()
                                               ListBox1.SelectedIndex = index
                                           End If
                                       End Sub
        ListBox1.ContextMenuStrip = contextMenu
    End Sub

    ' Every genre known, ticked where all the picked games have it; then no genre, and a new one
    Private Sub FillGenreMenu(menu As ToolStripMenuItem, games As List(Of String))
        menu.DropDownItems.Clear()
        Dim haveGenres = games.Select(Function(g) GenresOf(DetailsFor(g)).ToList()).ToList()
        For Each genre In KnownGenres()
            Dim genreName As String = genre
            Dim item As New ToolStripMenuItem(genreName) With {
                .Checked = haveGenres.All(Function(list) list.Contains(genreName, StringComparer.OrdinalIgnoreCase))}
            AddHandler item.Click, Sub(sender, e) SetGenres(games, genreName)
            menu.DropDownItems.Add(item)
        Next
        menu.DropDownItems.Add(New ToolStripSeparator())
        Dim noGenre As New ToolStripMenuItem("No Genre") With {.Checked = haveGenres.All(Function(list) list.Count = 0)}
        AddHandler noGenre.Click, Sub(sender, e) SetGenres(games, "")
        menu.DropDownItems.Add(noGenre)
        Dim newGenre As New ToolStripMenuItem("New Genre…")
        AddHandler newGenre.Click, Sub(sender, e)
                                       Dim typed As String = InputBox("Name of the new genre. Separate several with commas.", "New Genre")
                                       If typed.Trim() <> "" Then SetGenres(games, typed)
                                   End Sub
        menu.DropDownItems.Add(newGenre)
    End Sub

    Private Sub SetGenres(games As List(Of String), typed As String)
        Dim genres As String = String.Join(", ", typed.Split(","c).Select(Function(g) CanonicalGenre(g)).
            Where(Function(g) g <> "").Distinct(StringComparer.OrdinalIgnoreCase))
        SaveShownText()
        Dim failed As New List(Of String)
        For Each game In games
            Try
                WriteInfoFields(game, New Dictionary(Of String, String) From {{"Genre", genres}})
            Catch ex As Exception
                failed.Add($"{DisplayName(game)}: {ex.Message}")
            End Try
        Next
        AfterDetailsChanged()
        ShowFailures(failed, "Genre")
    End Sub

    Private Sub ShowFailures(failed As List(Of String), caption As String)
        If failed.Count = 0 Then Return
        MessageBox.Show("Could not save:" & Environment.NewLine & String.Join(Environment.NewLine, failed.Take(10)),
                        caption, MessageBoxButtons.OK, MessageBoxIcon.Warning)
    End Sub

    ' Redraws the list and the shown game's text after info files were changed
    Private Sub AfterDetailsChanged()
        Dim picked = SelectedGames()
        RefreshDetails()
        ApplyGameFilterKeeping(picked)
        If ListBox1.SelectedItem IsNot Nothing Then
            _lastSelectedGame = ListBox1.SelectedItem.ToString()
            LoadGameAssets(_lastSelectedGame)
        End If
    End Sub

    ' Edit Mode: title, year, publisher, developer and genre for one game or several.
    ' For several, a box left empty keeps each game's own value.
    Private Sub EditDetails(games As List(Of String))
        If games.Count = 0 Then Return
        SaveShownText()
        Dim oneGame As Boolean = games.Count = 1
        Dim firstGame As String = games(0)

        Dim startTitle As String = If(oneGame, DisplayName(firstGame), "")
        Dim start As New Dictionary(Of String, String) From {
            {"Year", If(oneGame, DetailsFor(firstGame).Year, "")},
            {"Publisher", If(oneGame, InfoValue(firstGame, "Publisher"), "")},
            {"Developer", If(oneGame, InfoValue(firstGame, "Developer"), "")},
            {"Genre", If(oneGame, String.Join(", ", GenresOf(DetailsFor(firstGame))), "")},
            {"Memory", If(oneGame, InfoValue(firstGame, "Memory"), "")}}
        If oneGame AndAlso start("Publisher") = "" Then start("Publisher") = DetailsFor(firstGame).Publisher

        Using dialog As New Form() With {
            .Text = If(oneGame, "Edit Details", $"Edit Details ({games.Count} games)"),
            .Icon = Me.Icon, .FormBorderStyle = FormBorderStyle.FixedDialog, .MaximizeBox = False, .MinimizeBox = False,
            .StartPosition = FormStartPosition.CenterParent, .ShowInTaskbar = False, .AutoSize = True,
            .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Font = Me.Font}

            Dim table As New TableLayoutPanel() With {.ColumnCount = 2, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .Padding = New Padding(12)}
            table.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
            table.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 300))
            Dim addRow = Sub(caption As String, box As Control)
                             table.Controls.Add(New Label() With {.Text = caption, .AutoSize = True, .Anchor = AnchorStyles.Left, .Margin = New Padding(0, 6, 8, 6)})
                             box.Dock = DockStyle.Fill
                             box.Margin = New Padding(0, 3, 0, 3)
                             table.Controls.Add(box)
                         End Sub

            If Not oneGame Then
                Dim note As New Label() With {.AutoSize = True, .MaximumSize = New Size(420, 0), .ForeColor = Color.DimGray, .Margin = New Padding(0, 0, 0, 8),
                    .Text = $"Changing {games.Count} games. A box left empty keeps each game's own value."}
                table.Controls.Add(note)
                table.SetColumnSpan(note, 2)
            End If
            Dim titleBox As New TextBox() With {.Text = startTitle}
            If oneGame Then addRow("Title:", titleBox)
            Dim yearBox As New TextBox() With {.Text = start("Year"), .MaxLength = 10}
            addRow("Year:", yearBox)
            Dim publisherBox As New TextBox() With {.Text = start("Publisher")}
            addRow("Publisher:", publisherBox)
            Dim developerBox As New TextBox() With {.Text = start("Developer")}
            addRow("Developer:", developerBox)
            Dim genreBox As New ComboBox() With {.DropDownStyle = ComboBoxStyle.DropDown, .Text = start("Genre"),
                                                 .AutoCompleteMode = AutoCompleteMode.SuggestAppend, .AutoCompleteSource = AutoCompleteSource.ListItems}
            genreBox.Items.AddRange(KnownGenres().Cast(Of Object)().ToArray())
            addRow("Genre:", genreBox)
            ' Atom: the memory it needs; empty means as found in its files
            Dim ramBox As New ComboBox() With {.DropDownStyle = ComboBoxStyle.DropDown, .Text = start("Memory")}
            ramBox.Items.AddRange(RAM_SIZES.Cast(Of Object)().ToArray())
            If ShowMemoryColumn Then addRow("RAM:", ramBox)
            Dim hint As New Label() With {.AutoSize = True, .ForeColor = Color.DimGray, .Margin = New Padding(0, 0, 0, 6),
                                          .Text = "Pick a genre or type your own; separate several with commas."}
            table.Controls.Add(New Label() With {.AutoSize = True})
            table.Controls.Add(hint)

            Dim buttons As New FlowLayoutPanel() With {.FlowDirection = FlowDirection.RightToLeft, .AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(0, 8, 0, 0)}
            Dim cancelChoice As New Button() With {.Text = "Cancel", .DialogResult = DialogResult.Cancel, .AutoSize = True}
            Dim saveChoice As New Button() With {.Text = "Save", .DialogResult = DialogResult.OK, .AutoSize = True}
            buttons.Controls.Add(cancelChoice)
            buttons.Controls.Add(saveChoice)
            table.Controls.Add(buttons)
            table.SetColumnSpan(buttons, 2)
            dialog.Controls.Add(table)
            dialog.AcceptButton = saveChoice
            dialog.CancelButton = cancelChoice
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return

            ' Only what was changed is written
            Dim typed As New Dictionary(Of String, String) From {
                {"Year", yearBox.Text.Trim()}, {"Publisher", publisherBox.Text.Trim()},
                {"Developer", developerBox.Text.Trim()},
                {"Genre", String.Join(", ", genreBox.Text.Split(","c).Select(Function(g) CanonicalGenre(g)).
                    Where(Function(g) g <> "").Distinct(StringComparer.OrdinalIgnoreCase))}}
            If ShowMemoryColumn Then typed("Memory") = ramBox.Text.Trim().ToUpperInvariant()
            Dim fields As New Dictionary(Of String, String)
            For Each pair In typed
                If oneGame Then
                    If pair.Value <> start(pair.Key) Then fields(pair.Key) = pair.Value
                ElseIf pair.Value <> "" Then
                    fields(pair.Key) = pair.Value
                End If
            Next

            If oneGame Then
                Dim newTitle As String = titleBox.Text.Trim()
                If newTitle <> startTitle Then
                    If newTitle = "" OrElse newTitle = CleanTitle(firstGame) Then
                        _titleOverrides.Remove(firstGame)
                    Else
                        _titleOverrides(firstGame) = newTitle
                    End If
                    SaveTitleOverrides()
                    If newTitle <> "" Then fields("Title") = newTitle
                End If
            End If

            Dim failed As New List(Of String)
            For Each game In If(fields.Count > 0, games, New List(Of String))
                Try
                    WriteInfoFields(game, fields)
                Catch ex As Exception
                    failed.Add($"{DisplayName(game)}: {ex.Message}")
                End Try
            Next
            AfterDetailsChanged()
            ShowFailures(failed, "Edit Details")
        End Using
    End Sub

    ' ===== RENAME, MOVE AND DELETE =====

    ' The picture, info and manual files that go with a game
    Private Function CompanionFiles(game As String) As List(Of String)
        Dim found As New List(Of String)
        For Each ext In _allowedImageExtensions
            Dim imagePath As String = Path.Combine(ImageFolder, game & ext)
            If File.Exists(imagePath) Then found.Add(imagePath)
        Next
        If File.Exists(InfoPathFor(game)) Then found.Add(InfoPathFor(game))
        found.AddRange(ManualFilesFor(game))
        Return found
    End Function

    ' The archive's files are shared between titles and found through its menu, so
    ' they stay as they are. Its titles can still have pictures, info and favourites.
    Private Function ArchiveGamesIn(games As List(Of String), action As String) As Boolean
        If Not games.Any(Function(g) _archiveEntries.ContainsKey(g)) Then Return False
        MessageBox.Show($"Titles from the Atom Software Archive can't be {action} here, because the archive's menu finds them by their own names and folders. " &
                        "You can still add pictures, info and manuals, and mark them as favourites.",
                        "Atom Software Archive", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Return True
    End Function

    Private Sub RenameGame(sender As Object, e As EventArgs)
        Dim games = SelectedGames()
        If Not _editModeEnabled OrElse games.Count <> 1 Then Return
        If ArchiveGamesIn(games, "renamed") Then Return
        Dim oldName As String = games(0)
        Dim newName As String = InputBox("Enter new name for the game file:", "Rename Game", oldName).Trim()
        If newName = "" OrElse newName = oldName Then Return
        If newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 Then
            MessageBox.Show("That name has characters a file name can't have.", "Rename Game", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        If _gameFiles.ContainsKey(newName) Then
            MessageBox.Show($"There is already a game called {newName}.", "Rename Game", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If

        Dim oldUefPath As String = Nothing
        If Not _gameFiles.TryGetValue(oldName, oldUefPath) OrElse Not File.Exists(oldUefPath) Then
            MessageBox.Show("Original game file not found!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
            Return
        End If
        Try
            SaveShownText()
            Dim companions = CompanionFiles(oldName)
            If Not SafeRenameFile(oldUefPath, Path.Combine(Path.GetDirectoryName(oldUefPath), newName & Path.GetExtension(oldUefPath))) Then
                MessageBox.Show("Failed to rename game file", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
                Return
            End If
            ' "Game.png" becomes "New.png", and "Game (Part 2).txt" becomes "New (Part 2).txt"
            For Each companion In companions
                Dim fileName As String = Path.GetFileName(companion)
                SafeRenameFile(companion, Path.Combine(Path.GetDirectoryName(companion), newName & fileName.Substring(oldName.Length)))
            Next
            Dim keptTitle As String = Nothing
            If _titleOverrides.TryGetValue(oldName, keptTitle) Then
                _titleOverrides.Remove(oldName)
                _titleOverrides(newName) = keptTitle
                SaveTitleOverrides()
            End If
            If _favourites.Remove(oldName) Then
                _favourites.Add(newName)
                SaveFavourites()
            End If

            _lastSelectedGame = ""
            LoadGames()
            Dim newIndex As Integer = ListBox1.Items.IndexOf(newName)
            If newIndex >= 0 Then
                ListBox1.ClearSelected()
                ListBox1.SelectedIndex = newIndex
            End If
        Catch ex As Exception
            MessageBox.Show($"Error renaming game: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
    End Sub

    Private Sub MoveGame(sender As Object, e As EventArgs)
        Dim games = SelectedGames()
        If Not _editModeEnabled OrElse games.Count = 0 Then Return
        If ArchiveGamesIn(games, "moved") Then Return
        Using folderDialog As New FolderBrowserDialog()
            folderDialog.Description = If(games.Count = 1, "Select destination folder for the game", $"Select destination folder for {games.Count} games")
            folderDialog.SelectedPath = GameFolder
            If folderDialog.ShowDialog() <> DialogResult.OK Then Return
            Dim failed As New List(Of String)
            Dim moved As Integer = 0
            For Each game In games
                Dim oldUefPath As String = Nothing
                If Not _gameFiles.TryGetValue(game, oldUefPath) Then Continue For
                If String.Equals(Path.GetDirectoryName(oldUefPath), folderDialog.SelectedPath, StringComparison.OrdinalIgnoreCase) Then Continue For
                If SafeRenameFile(oldUefPath, Path.Combine(folderDialog.SelectedPath, Path.GetFileName(oldUefPath))) Then
                    moved += 1
                Else
                    failed.Add(DisplayName(game))
                End If
            Next
            LoadGames()
            ApplyGameFilterKeeping(games)
            Dim message As String = $"{moved} game(s) moved."
            If failed.Count > 0 Then message &= Environment.NewLine & "Could not move: " & String.Join(", ", failed.Take(10))
            MessageBox.Show(message, "Move", MessageBoxButtons.OK, If(failed.Count > 0, MessageBoxIcon.Warning, MessageBoxIcon.Information))
        End Using
    End Sub

    Private Sub DeleteGame(sender As Object, e As EventArgs)
        Dim games = SelectedGames()
        If Not _editModeEnabled OrElse games.Count = 0 Then Return
        If ArchiveGamesIn(games, "deleted") Then Return
        Dim currentIndex As Integer = ListBox1.SelectedIndex
        Dim what As String = If(games.Count = 1, $"'{DisplayName(games(0))}'", $"these {games.Count} games")
        Dim result As DialogResult = MessageBox.Show(
            $"Are you sure you want to delete {what}?" & Environment.NewLine &
            "The game files and their pictures, info and manuals will be moved to the Recycle Bin.",
            "Confirm Deletion", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
        If result <> DialogResult.OK Then Return

        _shownTextGame = ""
        PrepareForFileOperation()
        Dim failed As New List(Of String)
        For Each game In games
            Dim uefPath As String = Nothing
            If Not _gameFiles.TryGetValue(game, uefPath) Then Continue For
            Try
                For Each doomed In {uefPath}.Concat(CompanionFiles(game))
                    If File.Exists(doomed) Then
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(doomed,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin)
                    End If
                Next
                _favourites.Remove(game)
                _titleOverrides.Remove(game)
            Catch ex As Exception
                failed.Add($"{DisplayName(game)}: {ex.Message}")
            End Try
        Next
        SaveFavourites()
        SaveTitleOverrides()
        _lastSelectedGame = ""
        LoadGames()
        If ListBox1.Items.Count > 0 Then
            ListBox1.ClearSelected()
            ListBox1.SelectedIndex = Math.Max(0, Math.Min(currentIndex, ListBox1.Items.Count - 1))
        End If
        ShowFailures(failed, "Delete")
    End Sub

    ' ===== MOVE INFO FROM THE MANUALS FOLDER (one-off, for collections from v1.2) =====
    ' v1.2 showed a game's Manuals\Game.txt in the info box, so many collections keep
    ' their game info there. This moves the ones ticked into the Info folder, where the
    ' downloads can fill in what they lack. Real text manuals can be left unticked;
    ' large files are unticked to start with, as they are more likely to be manuals.
    ' Each original is kept in Manuals\Moved to Info.

    Private Const MOVED_TO_INFO_FOLDER As String = "Moved to Info"
    Private Const LIKELY_MANUAL_BYTES As Long = 20 * 1024

    Private Class TextFileChoice
        Public Game As String
        Public FilePath As String
        Public Shown As String
        Public Overrides Function ToString() As String
            Return Shown
        End Function
    End Class

    Private Sub MoveInfoFromManuals()
        If Not _editModeEnabled Then Return
        SaveShownText()
        Dim choices As New List(Of TextFileChoice)
        For Each game In _allGames
            Dim textFile As String = Path.Combine(ManualFolder, game & ".txt")
            If Not File.Exists(textFile) Then Continue For
            Dim kilobytes As Long = (New FileInfo(textFile).Length + 1023) \ 1024
            Dim note As String = If(File.Exists(InfoPathFor(game)), ", added below its existing info", "")
            choices.Add(New TextFileChoice() With {.Game = game, .FilePath = textFile,
                                                  .Shown = $"{DisplayName(game)}  ({kilobytes} KB{note})"})
        Next
        If choices.Count = 0 Then
            MessageBox.Show("There are no game .txt files in the Manuals folder to move.", "Move Info",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If

        Dim picked As New List(Of TextFileChoice)
        Using dialog As New Form() With {
            .Text = "Move Info From Manuals Folder", .Icon = Me.Icon, .StartPosition = FormStartPosition.CenterParent,
            .Size = New Size(560, 520), .MinimumSize = New Size(420, 320), .ShowInTaskbar = False,
            .MinimizeBox = False, .Font = Me.Font}
            Dim intro As New Label() With {.Dock = DockStyle.Top, .Height = 64, .Padding = New Padding(10, 8, 10, 0),
                .Text = "Ticked files move to the Info folder, where Download Game Info and Pictures can fill in what they lack. " &
                        "Untick any that are real manuals; larger files start unticked. " &
                        "A copy of each is kept in Manuals\" & MOVED_TO_INFO_FOLDER & "."}
            Dim checkList As New CheckedListBox() With {.Dock = DockStyle.Fill, .CheckOnClick = True, .IntegralHeight = False}
            For Each choice In choices
                checkList.Items.Add(choice, New FileInfo(choice.FilePath).Length <= LIKELY_MANUAL_BYTES)
            Next
            Dim buttons As New FlowLayoutPanel() With {.Dock = DockStyle.Bottom, .Height = 44, .FlowDirection = FlowDirection.RightToLeft,
                                                       .Padding = New Padding(6)}
            Dim cancelChoice As New Button() With {.Text = "Cancel", .DialogResult = DialogResult.Cancel, .AutoSize = True}
            Dim moveChoice As New Button() With {.Text = "Move", .DialogResult = DialogResult.OK, .AutoSize = True}
            Dim noneChoice As New Button() With {.Text = "Tick None", .AutoSize = True}
            Dim allChoice As New Button() With {.Text = "Tick All", .AutoSize = True}
            AddHandler allChoice.Click, Sub(s, args)
                                            For index As Integer = 0 To checkList.Items.Count - 1
                                                checkList.SetItemChecked(index, True)
                                            Next
                                        End Sub
            AddHandler noneChoice.Click, Sub(s, args)
                                             For index As Integer = 0 To checkList.Items.Count - 1
                                                 checkList.SetItemChecked(index, False)
                                             Next
                                         End Sub
            buttons.Controls.AddRange(New Control() {cancelChoice, moveChoice, noneChoice, allChoice})
            dialog.Controls.Add(checkList)
            dialog.Controls.Add(intro)
            dialog.Controls.Add(buttons)
            dialog.AcceptButton = moveChoice
            dialog.CancelButton = cancelChoice
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            picked.AddRange(checkList.CheckedItems.Cast(Of TextFileChoice)())
        End Using
        If picked.Count = 0 Then Return

        Dim backupFolder As String = Path.Combine(ManualFolder, MOVED_TO_INFO_FOLDER)
        Dim moved As Integer = 0
        Dim failed As New List(Of String)
        For Each choice In picked
            Try
                Dim oldText As String = File.ReadAllText(choice.FilePath).Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Trim()
                Dim infoPath As String = InfoPathFor(choice.Game)
                Dim newText As String
                If File.Exists(infoPath) Then
                    ' Added after what the info file already says
                    Dim existing As String = File.ReadAllText(infoPath).Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Trim()
                    newText = InfoTextForSaving(existing & vbLf & vbLf & oldText)
                ElseIf _detailLine.IsMatch(oldText.Split(vbLf(0))(0)) Then
                    ' Already starts with lines such as "Title: Elite"
                    newText = InfoTextForSaving(oldText)
                Else
                    newText = InfoTextForSaving($"Title: {DisplayName(choice.Game)}" & vbLf &
                                                $"System: {_systemNames(_currentSystem)}" & vbLf & vbLf & "About:" & vbLf & oldText)
                End If
                Directory.CreateDirectory(InfoFolder)
                File.WriteAllText(infoPath, newText.Replace(vbLf, vbCrLf) & vbCrLf)
                Directory.CreateDirectory(backupFolder)
                Dim backupPath As String = Path.Combine(backupFolder, Path.GetFileName(choice.FilePath))
                If File.Exists(backupPath) Then File.Delete(backupPath)
                File.Move(choice.FilePath, backupPath)
                moved += 1
            Catch ex As Exception
                failed.Add($"{DisplayName(choice.Game)}: {ex.Message}")
            End Try
        Next
        AfterDetailsChanged()
        Dim message As String = $"{moved} file(s) moved to the Info folder. The originals are in Manuals\{MOVED_TO_INFO_FOLDER}."
        If moved > 0 Then message &= Environment.NewLine & Environment.NewLine &
            "Use Download Game Info and Pictures next to fill in any missing year, publisher or genre."
        If failed.Count > 0 Then message &= Environment.NewLine & Environment.NewLine & "Could not move:" & Environment.NewLine &
            String.Join(Environment.NewLine, failed.Take(10))
        MessageBox.Show(message, "Move Info", MessageBoxButtons.OK, If(failed.Count > 0, MessageBoxIcon.Warning, MessageBoxIcon.Information))
    End Sub

    ' ===== DOWNLOAD GAME INFO (Wikipedia, in the background) =====

    Private _downloading As Boolean = False

    Private Async Sub DownloadGameInfo(Optional chosen As List(Of String) = Nothing)
        If _downloading Then Return
        If Not _editModeEnabled Then
            MessageBox.Show("Switch Edit Mode on first.", "Download Game Info", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        If _currentSystem = "Atom" Then
            MessageBox.Show("There's no online source of Atom game details yet, so Download Game Info isn't available for the Atom. " &
                            "You can type a game's details in with Edit Details, and drag a picture onto the picture box.",
                            "Download Game Info", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim python As String = Path.Combine(Application.StartupPath, "python", "python.exe")
        Dim script As String = Path.Combine(Application.StartupPath, "acornassets.py")
        If Not File.Exists(python) OrElse Not File.Exists(script) Then
            MessageBox.Show("acornassets.py or the python folder is missing from the app folder.", "Download Game Info",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        ' Games with no info, games whose info has no year, publisher or genre, and on
        ' the BBC systems games with no picture as well
        Dim picturesToo As Boolean = _currentSystem <> "Electron"
        Dim missing = If(chosen, _allGames).Where(Function(game) Not File.Exists(InfoPathFor(game)) OrElse HasGaps(game) OrElse
                                          (picturesToo AndAlso Not HasPicture(game))).ToList()
        If missing.Count = 0 Then
            Dim who As String = If(chosen Is Nothing, "Every game already has", If(chosen.Count = 1, "This game already has", "These games already have"))
            MessageBox.Show(If(picturesToo, $"{who} its details and a picture.", $"{who} its details.").Replace("games already have its", "games already have their"),
                            "Download Game Info", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If

        SaveShownText()
        _downloading = True
        _downloadMenuItem.Enabled = False
        Dim jobsFile As String = Path.Combine(Path.GetTempPath(), "agl_info_jobs.txt")
        File.WriteAllLines(jobsFile, missing)
        Dim systemKey As String = _currentSystem
        Dim infoRoot As String = InfoFolder
        Dim imageRoot As String = ImageFolder
        Dim cacheFolder As String = SystemSettingsFolder(systemKey)
        Dim summary As String = ""
        Dim problem As String = ""
        _statusLabel.Text = $"Downloading game info: 0 of {missing.Count}"

        Await Task.Run(
            Sub()
                Try
                    Dim startInfo As New ProcessStartInfo() With {
                        .FileName = python,
                        .Arguments = $"-I ""{script}"" --jobs ""{jobsFile}"" --system {systemKey} --info-root ""{infoRoot}"" --image-root ""{imageRoot}"" --cache ""{cacheFolder}""",
                        .UseShellExecute = False, .CreateNoWindow = True,
                        .RedirectStandardOutput = True, .RedirectStandardError = True,
                        .StandardOutputEncoding = System.Text.Encoding.UTF8}
                    Using downloader As Process = Process.Start(startInfo)
                        _childProcesses.Add(downloader)
                        Dim errors = downloader.StandardError.ReadToEndAsync()
                        Dim found As Integer = 0
                        While True
                            Dim line As String = downloader.StandardOutput.ReadLine()
                            If line Is Nothing Then Exit While
                            If line.StartsWith("Progress: ") Then
                                Dim counted As String = line.Substring(10).Split(" "c)(0)
                                Me.BeginInvoke(Sub() _statusLabel.Text = $"Downloading game info: {counted.Replace("/", " of ")}")
                            ElseIf line.StartsWith("Found: ") Then
                                found += 1
                                If found Mod 10 = 0 Then Me.BeginInvoke(Sub() RefreshDetails())
                            ElseIf line.StartsWith("Summary: ") Then
                                summary = line.Substring(9)
                            ElseIf line.StartsWith("Error: ") Then
                                problem = line.Substring(7)
                            End If
                        End While
                        downloader.WaitForExit()
                        _childProcesses.Remove(downloader)
                        If summary = "" AndAlso problem = "" Then problem = errors.Result.Trim()
                    End Using
                Catch ex As Exception
                    problem = ex.Message
                End Try
            End Sub)

        _downloading = False
        _downloadMenuItem.Enabled = _editModeEnabled
        _statusLabel.Text = ""
        If systemKey = _currentSystem Then AfterDetailsChanged()
        If problem <> "" Then
            MessageBox.Show("The download stopped: " & problem & Environment.NewLine & Environment.NewLine &
                            "Check the internet connection and try again. Games already done are kept.",
                            "Download Game Info", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        Else
            MessageBox.Show("Downloaded: " & summary & "." & Environment.NewLine & Environment.NewLine &
                            "Details you already had were kept; only empty ones were filled in." & Environment.NewLine &
                            "Games not found can be tried again at any time, or you can type their details in Edit Mode.",
                            "Download Game Info", MessageBoxButtons.OK, MessageBoxIcon.Information)
        End If
    End Sub

    ' ===== IMPORTING GAMES AND MANUALS (Edit Mode) =====

    Private _importGamesMenuItem As ToolStripMenuItem = Nothing
    Private _importManualsMenuItem As ToolStripMenuItem = Nothing
    Private _importing As Boolean = False

    ' Copies the games in a folder (and its subfolders, kept as they are) into this
    ' system's games folder in the background. Files already there are left alone.
    Private Async Sub ImportGamesFromFolder()
        If _importing Then
            MessageBox.Show("An import is already running.", "Import Games", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim sourceRoot As String
        Using folderDialog As New FolderBrowserDialog() With {.Description = $"Choose a folder of {_systemNames(_currentSystem)} games to import"}
            If folderDialog.ShowDialog(Me) <> DialogResult.OK Then Return
            sourceRoot = folderDialog.SelectedPath
        End Using
        Dim targetRoot As String = GameFolder
        Dim gamesRoot As String = Path.GetFullPath(targetRoot).TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar
        Dim fullSource As String = Path.GetFullPath(sourceRoot).TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar
        If fullSource.StartsWith(gamesRoot, StringComparison.OrdinalIgnoreCase) Then
            MessageBox.Show("That folder is already part of the games folder.", "Import Games", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If

        _importing = True
        Dim copied As Integer = 0, skipped As Integer = 0
        Dim failed As New List(Of String)
        _statusLabel.Text = "Looking for games…"
        Try
            Await Task.Run(Sub()
                               Dim found As New List(Of String)
                               Try
                                   found.AddRange(Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories).Where(Function(f) IsGameFile(f)))
                               Catch ex As Exception
                                   failed.Add($"{sourceRoot}: {ex.Message}")
                               End Try
                               For index As Integer = 0 To found.Count - 1
                                   Dim source As String = found(index)
                                   Dim target As String = Path.Combine(targetRoot, Path.GetRelativePath(sourceRoot, source))
                                   Try
                                       If File.Exists(target) Then
                                           skipped += 1
                                       Else
                                           Directory.CreateDirectory(Path.GetDirectoryName(target))
                                           File.Copy(source, target)
                                           copied += 1
                                       End If
                                   Catch ex As Exception
                                       failed.Add($"{Path.GetFileName(source)}: {ex.Message}")
                                   End Try
                                   If index Mod 20 = 0 Then
                                       Dim shown As Integer = index + 1
                                       Dim total As Integer = found.Count
                                       Try
                                           Me.BeginInvoke(Sub() _statusLabel.Text = $"Copying games: {shown:N0} of {total:N0}")
                                       Catch ex As InvalidOperationException
                                           ' the window is closing
                                       End Try
                                   End If
                               Next
                           End Sub)
        Finally
            _importing = False
        End Try
        If Me.IsDisposed Then Return
        _statusLabel.Text = ""
        If copied > 0 Then LoadGames()
        Dim summary As String = $"Copied {copied:N0} game file{If(copied = 1, "", "s")} into {targetRoot}."
        If skipped > 0 Then summary &= $" {skipped:N0} {If(skipped = 1, "was", "were")} already there."
        If copied > 0 AndAlso _currentSystem <> "Atom" Then
            summary &= Environment.NewLine & Environment.NewLine & "Use Download Game Info and Pictures to fill in their details."
        End If
        MessageBox.Show(Me, summary, "Import Games", MessageBoxButtons.OK, MessageBoxIcon.Information)
        ShowFailures(failed, "Import Games")
    End Sub

    ' A title as a matching key: lower case letters and digits only, "The" and
    ' machine names dropped, II as 2 and so on, as acornassets.py matches names
    Private Shared ReadOnly _articles As New HashSet(Of String) From {"the", "a", "an"}
    Private Shared ReadOnly _roman As New Dictionary(Of String, String) From {{"ii", "2"}, {"iii", "3"}, {"iv", "4"}, {"v", "5"}, {"vi", "6"}}

    Private Shared Function NameKey(title As String) As String
        Dim lower As String = title.ToLowerInvariant().Replace("&", " and ").Replace("_", " ")
        lower = Regex.Replace(lower, ",\s*(the|a|an)$", "")
        Dim words = Regex.Matches(lower, "[a-z0-9]+").Cast(Of Match)().
            Select(Function(m) If(_roman.ContainsKey(m.Value), _roman(m.Value), m.Value)).ToList()
        words = DropMachineWords(words)
        While words.Count > 1 AndAlso _articles.Contains(words(0))
            words.RemoveAt(0)
        End While
        Return String.Concat(words)
    End Function

    ' The key of a name's title (before any brackets), and of the part before a subtitle
    Private Shared Function NameKeys(name As String) As List(Of String)
        Dim title As String = Regex.Split(name, "\s*[(\[]")(0).Trim()
        Dim keys As New List(Of String) From {NameKey(title)}
        For Each separator In {" - ", ": "}
            If title.Contains(separator) Then keys.Add(NameKey(title.Substring(0, title.IndexOf(separator))))
        Next
        Return keys.Where(Function(k) k <> "").Distinct().ToList()
    End Function

    ' Copies the manuals in a folder (and its subfolders) to the games they belong to,
    ' matched by title. A manual whose title fits more than one game, or none, is left.
    Private Async Sub ImportManualsFromFolder()
        Dim source As String
        Using folderDialog As New FolderBrowserDialog() With {.Description = "Choose a folder of manuals to match to your games"}
            If folderDialog.ShowDialog(Me) <> DialogResult.OK Then Return
            source = folderDialog.SelectedPath
        End Using
        ' Each game by its title's key (its file name and the name shown in the list)
        Dim byKey As New Dictionary(Of String, List(Of String))
        For Each game In _allGames
            For Each key In NameKeys(game).Concat(NameKeys(DisplayName(game))).Distinct()
                If Not byKey.ContainsKey(key) Then byKey(key) = New List(Of String)
                If Not byKey(key).Contains(game) Then byKey(key).Add(game)
            Next
        Next
        Dim manualRoot As String = ManualFolder
        Dim copied As Integer = 0, already As Integer = 0, unmatched As Integer = 0, unsure As Integer = 0
        Dim failed As New List(Of String)
        _statusLabel.Text = "Matching manuals…"
        Await Task.Run(Sub()
                           Dim manuals As New List(Of String)
                           Try
                               manuals.AddRange(Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories).
                                   Where(Function(f) _allowedManualExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())))
                           Catch ex As Exception
                               failed.Add($"{source}: {ex.Message}")
                           End Try
                           For Each manual In manuals
                               Dim stem As String = Path.GetFileNameWithoutExtension(manual)
                               Dim games As New List(Of String)
                               For Each key In NameKeys(stem)
                                   Dim matches As List(Of String) = Nothing
                                   If byKey.TryGetValue(key, matches) Then games.AddRange(matches)
                               Next
                               games = games.Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                               If games.Count = 0 Then
                                   unmatched += 1
                                   Continue For
                               End If
                               If games.Count > 1 Then
                                   unsure += 1
                                   Continue For
                               End If
                               ' Tags such as (Map) or (Side B) after the title are kept
                               Dim tags As String = ""
                               Dim bracket As Integer = stem.IndexOfAny({"("c, "["c})
                               If bracket > 0 Then tags = " " & stem.Substring(bracket).Trim()
                               Dim target As String = Path.Combine(manualRoot, games(0) & tags & Path.GetExtension(manual).ToLowerInvariant())
                               Try
                                   If File.Exists(target) Then
                                       already += 1
                                   Else
                                       Directory.CreateDirectory(manualRoot)
                                       File.Copy(manual, target)
                                       copied += 1
                                   End If
                               Catch ex As Exception
                                   failed.Add($"{Path.GetFileName(manual)}: {ex.Message}")
                               End Try
                           Next
                       End Sub)
        If Me.IsDisposed Then Return
        _statusLabel.Text = ""
        Dim summary As String = $"Copied {copied:N0} manual{If(copied = 1, "", "s")} to {manualRoot}."
        If already > 0 Then summary &= $" {already:N0} {If(already = 1, "was", "were")} already there."
        If unsure > 0 Then summary &= $" {unsure:N0} matched more than one game and {If(unsure = 1, "was", "were")} left: add {If(unsure = 1, "it", "them")} with Add Manual."
        If unmatched > 0 Then summary &= $" {unmatched:N0} matched no game."
        MessageBox.Show(Me, summary, "Import Manuals", MessageBoxButtons.OK, MessageBoxIcon.Information)
        ShowFailures(failed, "Import Manuals")
        If ListBox1.SelectedItem IsNot Nothing Then ShowManuals(ListBox1.SelectedItem.ToString())
    End Sub

    ' ===== START-UP =====

    Private Sub Form1_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        Me.StartPosition = FormStartPosition.Manual
        Me.Location = New Point(Screen.PrimaryScreen.WorkingArea.Left, Screen.PrimaryScreen.WorkingArea.Top)
        Me.Icon = New Icon(Me.GetType(), "Icon.ico")
        AddHandler TimerResetStatus.Tick, AddressOf ResetStatusMessage

        RunDeleteTempFiles()
        ResetBlockLabels()
        MoveToSystemLayout()
        EnsureSystemFolders()
        InitializeMenuStrip()
        AddStatusLabels()
        AddFastLoadControls()
        SetUpGameList()
        InitializeManualButton()
        LoadSettings()
        InitializeContextMenu()
        InitializeResizing()
        AddHandler RichTextBox1.Leave, Sub(s, args) SaveShownText()
        ToggleEditMode(False)

        tapeCounterTimer = New Timer() With {.Interval = 1000}
        AddHandler tapeCounterTimer.Tick, AddressOf UpdateTapeCounter

        LoadGames()
        RestoreLastGame()
    End Sub

    ' Tape details and download progress, on a line below the tape controls
    Private Sub AddStatusLabels()
        Dim lineTop As Integer = Math.Max(GroupBox1.Bottom, Math.Max(GroupBox2.Bottom, GroupBox3.Bottom)) + 6
        Me.ClientSize = New Size(Me.ClientSize.Width, lineTop + 22)
        _tapeInfoLabel = New Label() With {.AutoSize = True, .Location = New Point(GroupBox3.Left, lineTop), .ForeColor = Color.DimGray}
        _statusLabel = New Label() With {.AutoSize = False, .TextAlign = ContentAlignment.TopRight, .ForeColor = Color.DimGray,
                                         .Size = New Size(360, 18), .Location = New Point(Me.ClientSize.Width - 372, lineTop)}
        Me.Controls.Add(_tapeInfoLabel)
        Me.Controls.Add(_statusLabel)
    End Sub

    Private Sub InitializeMenuStrip()
        Dim menuStrip As New MenuStrip()

        Dim fileMenuItem As New ToolStripMenuItem("File")
        Dim exitMenuItem As New ToolStripMenuItem("Exit")
        AddHandler exitMenuItem.Click, Sub(sender, e) Me.Close()
        fileMenuItem.DropDownItems.Add(exitMenuItem)
        menuStrip.Items.Add(fileMenuItem)

        menuStrip.Items.Add(BuildSystemMenu())

        Dim editModeMenuItem As New ToolStripMenuItem("Edit Mode")
        _editModeMenuItem = New ToolStripMenuItem("Editor Off")
        AddHandler _editModeMenuItem.Click, AddressOf EditModeToolStripMenuItem_Click
        editModeMenuItem.DropDownItems.Add(_editModeMenuItem)
        editModeMenuItem.DropDownItems.Add(New ToolStripSeparator())
        _downloadMenuItem = New ToolStripMenuItem("Download Game Info and Pictures") With {.Enabled = False}
        AddHandler _downloadMenuItem.Click, Sub(sender, e) DownloadGameInfo()
        editModeMenuItem.DropDownItems.Add(_downloadMenuItem)
        _moveInfoMenuItem = New ToolStripMenuItem("Move Info From Manuals Folder…") With {.Enabled = False}
        AddHandler _moveInfoMenuItem.Click, Sub(sender, e) MoveInfoFromManuals()
        editModeMenuItem.DropDownItems.Add(_moveInfoMenuItem)
        editModeMenuItem.DropDownItems.Add(New ToolStripSeparator())
        _importGamesMenuItem = New ToolStripMenuItem("Import Games From Folder…") With {.Enabled = False}
        AddHandler _importGamesMenuItem.Click, Sub(sender, e) ImportGamesFromFolder()
        editModeMenuItem.DropDownItems.Add(_importGamesMenuItem)
        _importManualsMenuItem = New ToolStripMenuItem("Import Manuals From Folder…") With {.Enabled = False}
        AddHandler _importManualsMenuItem.Click, Sub(sender, e) ImportManualsFromFolder()
        editModeMenuItem.DropDownItems.Add(_importManualsMenuItem)
        menuStrip.Items.Add(editModeMenuItem)

        Dim settingsMenuItem As New ToolStripMenuItem("Settings")
        AddHandler settingsMenuItem.Click, AddressOf OpenSettingsForm
        menuStrip.Items.Add(settingsMenuItem)

        Dim helpMenuItem As New ToolStripMenuItem("Help")
        AddHandler helpMenuItem.Click, AddressOf ShowFormattedHelp
        menuStrip.Items.Add(helpMenuItem)

        Dim aboutMenuItem As New ToolStripMenuItem("About")
        AddHandler aboutMenuItem.Click, AddressOf OpenAboutForm
        menuStrip.Items.Add(aboutMenuItem)

        Me.Controls.Add(menuStrip)
        menuStrip.Dock = DockStyle.Top
    End Sub

    Private Sub ResetStatusMessage(sender As Object, e As EventArgs)
        TimerResetStatus.Stop()
        LblTapeStatus.Text = "Ready"
    End Sub

    Private Sub OpenSettingsForm(sender As Object, e As EventArgs)
        SaveShownText()
        Using settings As New SettingsForm() With {
            .SettingsFilePath = SettingsFilePath, .SystemName = _systemNames(_currentSystem),
            .SystemFolder = SystemRoot(_currentSystem)}
            settings.ShowDialog(Me)
            If Not settings.Saved Then Return
        End Using
        LoadSettings()
        _lastSelectedGame = ""
        LoadGames()
    End Sub

    Private Sub ShowFormattedHelp(sender As Object, e As EventArgs)
        Using helpWindow As New HelpForm()
            helpWindow.ShowDialog(Me)
        End Using
    End Sub

    Private Sub OpenAboutForm(sender As Object, e As EventArgs)
        Using about As New AboutForm()
            about.ShowDialog(Me)
        End Using
    End Sub

    ' ===== RESIZING =====
    ' The window can be dragged larger or maximised, but not made smaller than its
    ' designed size. The picture grows first, keeping its shape, as far as the height
    ' allows with the info box below it kept at least its original height; the list
    ' takes the rest of the width and height, and the tape controls stay along the bottom.

    Private _baseClient As Size
    Private ReadOnly _baseBounds As New Dictionary(Of Control, Rectangle)
    Private _layoutReady As Boolean = False

    Private Sub InitializeResizing()
        Dim fixedControls As New List(Of Control) From {ListBox1, SearchBox, PictureBox1, RichTextBox1,
                                                        GroupBox1, GroupBox2, GroupBox3, Label1, LblCurrentGame}
        If _tapeInfoLabel IsNot Nothing Then fixedControls.Add(_tapeInfoLabel)
        If _statusLabel IsNot Nothing Then fixedControls.Add(_statusLabel)
        If _fastLoadCombo IsNot Nothing Then fixedControls.Add(_fastLoadCombo)
        If _tapeProgress IsNot Nothing Then fixedControls.Add(_tapeProgress)
        For Each item As Control In fixedControls
            _baseBounds(item) = item.Bounds
        Next
        _baseClient = Me.ClientSize
        Me.FormBorderStyle = FormBorderStyle.Sizable
        Me.MaximizeBox = True
        Me.MinimizeBox = True
        Me.MinimumSize = Me.Size
        _layoutReady = True
        AddHandler Me.Resize, Sub(sender, e) LayoutForSize()
    End Sub

    Private Sub LayoutForSize()
        If Not _layoutReady OrElse Me.WindowState = FormWindowState.Minimized Then Return

        Dim extraWidth As Integer = Math.Max(0, Me.ClientSize.Width - _baseClient.Width)
        Dim extraHeight As Integer = Math.Max(0, Me.ClientSize.Height - _baseClient.Height)
        Dim picture As Rectangle = _baseBounds(PictureBox1)
        Dim textArea As Rectangle = _baseBounds(RichTextBox1)
        Dim list As Rectangle = _baseBounds(ListBox1)
        Dim search As Rectangle = _baseBounds(SearchBox)

        Dim columnGap As Integer = picture.Left - list.Right
        Dim rightMargin As Integer = _baseClient.Width - picture.Right
        Dim rowGap As Integer = textArea.Top - picture.Bottom
        Dim areaBottom As Integer = textArea.Bottom + extraHeight

        ' Widest picture that keeps its shape and leaves the info box its original height
        Dim widestForHeight As Integer = CInt(Math.Floor((areaBottom - picture.Top - rowGap - textArea.Height) * picture.Width / picture.Height))
        Dim imageWidth As Integer = Math.Max(picture.Width, Math.Min(picture.Width + extraWidth, widestForHeight))
        Dim imageHeight As Integer = CInt(Math.Round(imageWidth * picture.Height / picture.Width))
        Dim columnLeft As Integer = Me.ClientSize.Width - rightMargin - imageWidth
        Dim textTop As Integer = picture.Top + imageHeight + rowGap

        PictureBox1.Bounds = New Rectangle(columnLeft, picture.Top, imageWidth, imageHeight)
        RichTextBox1.Bounds = New Rectangle(columnLeft, textTop, imageWidth, areaBottom - textTop)
        PlaceManualButton()

        ' The list, and the search box and view choice above it, take the rest of the width
        Dim listWidth As Integer = Math.Max(list.Width, columnLeft - columnGap - list.Left)
        Dim widthGained As Integer = listWidth - list.Width
        ListBox1.Bounds = New Rectangle(list.Left, list.Top, listWidth, list.Height + extraHeight)
        SearchBox.Bounds = New Rectangle(search.Left, search.Top, search.Width + widthGained, search.Height)
        PlaceFilterControls()
        If _listHeader IsNot Nothing Then _listHeader.Bounds = New Rectangle(ListBox1.Left, ListBox1.Top - HEADER_HEIGHT, ListBox1.Width, HEADER_HEIGHT)

        ' Tape controls: Tape Control on the left, Tape Counter and Game Saves on the right
        MoveFromBase(GroupBox3, 0, extraHeight)
        MoveFromBase(GroupBox2, extraWidth, extraHeight)
        MoveFromBase(GroupBox1, extraWidth, extraHeight)
        MoveFromBase(Label1, 0, extraHeight)
        MoveFromBase(LblCurrentGame, 0, extraHeight)
        If _tapeInfoLabel IsNot Nothing Then MoveFromBase(_tapeInfoLabel, 0, extraHeight)
        If _statusLabel IsNot Nothing Then MoveFromBase(_statusLabel, extraWidth, extraHeight)
        If _fastLoadCombo IsNot Nothing Then MoveFromBase(_fastLoadCombo, 0, extraHeight)
        If _tapeProgress IsNot Nothing Then MoveFromBase(_tapeProgress, 0, extraHeight)
    End Sub

    Private Sub MoveFromBase(item As Control, across As Integer, down As Integer)
        Dim original As Rectangle = Nothing
        If Not _baseBounds.TryGetValue(item, original) Then Return
        item.Location = New Point(original.Left + across, original.Top + down)
    End Sub

    ' ===== FILES =====

    Private Sub ReleaseImageResources()
        If PictureBox1.Image IsNot Nothing Then
            Dim oldImage = PictureBox1.Image
            PictureBox1.Image = Nothing
            oldImage.Dispose()
            _currentImagePath = ""
        End If
    End Sub

    Public Sub PrepareForFileOperation()
        ReleaseImageResources()
        Application.DoEvents()
    End Sub

    Public Function SafeRenameFile(oldPath As String, newPath As String) As Boolean
        Try
            PrepareForFileOperation()
            If File.Exists(oldPath) Then
                Directory.CreateDirectory(Path.GetDirectoryName(newPath))
                File.Move(oldPath, newPath)
                Return True
            End If
            Return False
        Catch ex As Exception
            Debug.WriteLine($"Failed to rename {oldPath} to {newPath}: {ex.Message}")
            Return False
        End Try
    End Function

    ' ===== DRAG AND DROP (Edit Mode) =====

    Private Sub ListBox1_DragEnter(sender As Object, e As DragEventArgs) Handles ListBox1.DragEnter
        e.Effect = DragDropEffects.None
        If Not _editModeEnabled OrElse Not e.Data.GetDataPresent(DataFormats.FileDrop) Then Return
        Dim files() As String = CType(e.Data.GetData(DataFormats.FileDrop), String())
        If files.Any(Function(f) IsGameFile(f)) Then e.Effect = DragDropEffects.Copy
    End Sub

    Private Sub ListBox1_DragDrop(sender As Object, e As DragEventArgs) Handles ListBox1.DragDrop
        If Not _editModeEnabled Then Return
        Dim files() As String = CType(e.Data.GetData(DataFormats.FileDrop), String())
        Dim uefFiles = files.Where(Function(f) IsGameFile(f)).ToArray()
        If uefFiles.Length = 0 Then Return

        Dim successCount As Integer = 0
        Dim errorMessages As New List(Of String)
        For Each sourceFile In uefFiles
            Try
                Dim fileName = Path.GetFileName(sourceFile)
                Dim destPath = Path.Combine(GameFolder, fileName)
                If File.Exists(destPath) AndAlso MessageBox.Show($"The file {fileName} already exists. Overwrite?", "File Exists",
                                                                 MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Continue For
                File.Copy(sourceFile, destPath, True)
                successCount += 1
            Catch ex As Exception
                errorMessages.Add($"Error copying {Path.GetFileName(sourceFile)}: {ex.Message}")
            End Try
        Next
        LoadGames()
        Dim message = $"{successCount} game(s) added to {_systemNames(_currentSystem)}."
        If errorMessages.Count > 0 Then message &= Environment.NewLine & Environment.NewLine & "Errors:" & Environment.NewLine & String.Join(Environment.NewLine, errorMessages)
        MessageBox.Show(message, "Import Complete", MessageBoxButtons.OK, If(errorMessages.Count > 0, MessageBoxIcon.Warning, MessageBoxIcon.Information))
    End Sub

    Private Sub InitializeGameFolderWatcher()
        If Not Directory.Exists(GameFolder) Then Return
        _gameFolderWatcher = New FileSystemWatcher() With {
            .Path = GameFolder,
            .NotifyFilter = NotifyFilters.FileName Or NotifyFilters.LastWrite,
            .Filter = "*",
            .IncludeSubdirectories = True,
            .EnableRaisingEvents = True
        }
    End Sub

    Private Sub GameFolderWatcher_Changed(sender As Object, e As FileSystemEventArgs) Handles _gameFolderWatcher.Changed, _gameFolderWatcher.Created, _gameFolderWatcher.Deleted, _gameFolderWatcher.Renamed
        ' Only game files (UEF, and on the Atom ATM or no extension) change the list
        Dim ext As String = Path.GetExtension(e.FullPath).ToLowerInvariant()
        If ext <> ".uef" AndAlso ext <> ".atm" AndAlso ext <> "" Then Return
        Me.BeginInvoke(Sub()
                           If IsTapePlaying() Then Return
                           Dim picked = SelectedGames()
                           _lastSelectedGame = ""
                           LoadGames()
                           ApplyGameFilterKeeping(picked)
                       End Sub)
    End Sub

    Private Sub PictureBox1_DragEnter(sender As Object, e As DragEventArgs) Handles PictureBox1.DragEnter
        e.Effect = DragDropEffects.None
        If Not _editModeEnabled Then Return
        If e.Data.GetDataPresent(DataFormats.FileDrop) Then
            Dim files() As String = CType(e.Data.GetData(DataFormats.FileDrop), String())
            If files IsNot Nothing AndAlso files.Length = 1 AndAlso
               _allowedImageExtensions.Contains(Path.GetExtension(files(0)).ToLower()) Then e.Effect = DragDropEffects.Copy
            Return
        End If
        ' An image dragged from a web page: browsers offer its picture, its address or both
        If WEB_DROP_FORMATS.Any(Function(f) e.Data.GetDataPresent(f)) Then
            e.Effect = If((e.AllowedEffect And DragDropEffects.Copy) <> DragDropEffects.None, DragDropEffects.Copy, DragDropEffects.Link)
        End If
    End Sub

    ' What browsers put on a dragged image, in the order they are tried
    Private Shared ReadOnly WEB_DROP_FORMATS As String() = {
        "FileContents", "HTML Format", "application/x-moz-file-promise-url", "text/x-moz-url",
        "UniformResourceLocatorW", "UniformResourceLocator", DataFormats.UnicodeText, DataFormats.Text}

    Private Shared ReadOnly _webClient As New System.Net.Http.HttpClient() With {.Timeout = TimeSpan.FromSeconds(30)}

    Private Async Sub PictureBox1_DragDrop(sender As Object, e As DragEventArgs) Handles PictureBox1.DragDrop
        If Not _editModeEnabled OrElse ListBox1.SelectedIndex = -1 Then
            MessageBox.Show("Please enable Edit Mode and select a game first!", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        Dim selectedGame As String = ListBox1.SelectedItem.ToString()

        ' A file from this PC, as before
        If e.Data.GetDataPresent(DataFormats.FileDrop) Then
            Dim files() As String = CType(e.Data.GetData(DataFormats.FileDrop), String())
            If files IsNot Nothing AndAlso files.Length > 0 Then
                Try
                    SaveGameImage(selectedGame, File.ReadAllBytes(files(0)))
                Catch ex As Exception
                    MessageBox.Show($"Error saving image: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
                End Try
                Return
            End If
        End If

        ' From a web page. What was dropped has to be read now, while the drop lasts;
        ' downloading can come after.
        Dim picture As Byte() = Nothing
        Dim addresses As List(Of String) = Nothing
        Try
            picture = DroppedPictureBytes(e.Data)
            addresses = DroppedImageAddresses(e.Data)
        Catch ex As Exception
            Debug.WriteLine($"Could not read the drop: {ex.Message}")
        End Try

        Try
            If picture IsNot Nothing AndAlso ImageExtensionOf(picture) IsNot Nothing Then
                SaveGameImage(selectedGame, picture)
                Return
            End If
            If addresses Is Nothing OrElse addresses.Count = 0 Then
                MessageBox.Show("That couldn't be read as a picture. Try saving it from the browser and dropping the saved file.",
                                "Image", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            Cursor = Cursors.WaitCursor
            Dim lastProblem As String = ""
            For Each address As String In addresses
                Try
                    Dim bytes As Byte() = Await DownloadImageBytes(address)
                    If ImageExtensionOf(bytes) IsNot Nothing Then
                        ' The game may have changed while it downloaded
                        If ListBox1.SelectedItem Is Nothing OrElse ListBox1.SelectedItem.ToString() <> selectedGame Then Return
                        SaveGameImage(selectedGame, bytes)
                        Return
                    End If
                    lastProblem = If(IsWebp(bytes), "it is a WebP picture, which the app can't show. Save it from the browser as PNG or JPEG and drop that file.",
                                     "the address didn't lead to a picture.")
                Catch ex As Exception
                    lastProblem = ex.Message
                End Try
            Next
            MessageBox.Show($"Could not use that picture: {lastProblem}", "Image", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Catch ex As Exception
            MessageBox.Show($"Error saving image: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
        Finally
            Cursor = Cursors.Default
        End Try
    End Sub

    ' Saves a picture as the game's image, replacing any it had, and shows it
    Private Sub SaveGameImage(selectedGame As String, bytes As Byte())
        Dim extension As String = ImageExtensionOf(bytes)
        If extension Is Nothing Then Throw New InvalidDataException("That file isn't a PNG, JPEG, GIF or BMP picture.")
        ' Must be a picture the app can show
        Using check As New MemoryStream(bytes)
            Using loaded As Image = Image.FromStream(check)
            End Using
        End Using
        ReleaseImageResources()
        For Each ext In _allowedImageExtensions
            Dim oldImage As String = Path.Combine(ImageFolder, selectedGame & ext)
            If File.Exists(oldImage) Then File.Delete(oldImage)
        Next
        Directory.CreateDirectory(ImageFolder)
        File.WriteAllBytes(Path.Combine(ImageFolder, selectedGame & extension), bytes)
        LoadGameAssets(selectedGame)
    End Sub

    ' The kind of picture from its first bytes, not from a name or address
    Private Shared Function ImageExtensionOf(bytes As Byte()) As String
        If bytes Is Nothing OrElse bytes.Length < 8 Then Return Nothing
        If bytes(0) = &H89 AndAlso bytes(1) = &H50 AndAlso bytes(2) = &H4E AndAlso bytes(3) = &H47 Then Return ".png"
        If bytes(0) = &HFF AndAlso bytes(1) = &HD8 AndAlso bytes(2) = &HFF Then Return ".jpg"
        If bytes(0) = &H47 AndAlso bytes(1) = &H49 AndAlso bytes(2) = &H46 AndAlso bytes(3) = &H38 Then Return ".gif"
        If bytes(0) = &H42 AndAlso bytes(1) = &H4D Then Return ".bmp"
        Return Nothing
    End Function

    Private Shared Function IsWebp(bytes As Byte()) As Boolean
        Return bytes IsNot Nothing AndAlso bytes.Length >= 12 AndAlso
            System.Text.Encoding.ASCII.GetString(bytes, 0, 4) = "RIFF" AndAlso System.Text.Encoding.ASCII.GetString(bytes, 8, 4) = "WEBP"
    End Function

    ' Chrome and Edge hand over the picture itself, as a file that isn't on disk
    Private Shared Function DroppedPictureBytes(data As IDataObject) As Byte()
        If Not data.GetDataPresent("FileContents") Then Return Nothing
        Dim contents = TryCast(data.GetData("FileContents"), MemoryStream)
        Return contents?.ToArray()
    End Function

    ' Addresses the dropped picture may be at, best first: the <img> in the dragged
    ' HTML (an image inside a link would otherwise give the link's page), then the
    ' addresses browsers offer for the drag
    Private Shared Function DroppedImageAddresses(data As IDataObject) As List(Of String)
        Dim found As New List(Of String)
        Dim pageAddress As String = Nothing
        Dim html As String = ReadDropText(data, "HTML Format")
        If html IsNot Nothing Then
            Dim source = Regex.Match(html, "^SourceURL:(\S+)", RegexOptions.Multiline)
            If source.Success Then pageAddress = source.Groups(1).Value.Trim()
            For Each img As Match In Regex.Matches(html, "<img\b[^>]*?\bsrc\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase)
                found.Add(System.Net.WebUtility.HtmlDecode(img.Groups(1).Value))
            Next
        End If
        For Each dropFormat As String In {"application/x-moz-file-promise-url", "text/x-moz-url", "UniformResourceLocatorW", "UniformResourceLocator",
                            DataFormats.UnicodeText, DataFormats.Text}
            Dim offered As String = ReadDropText(data, dropFormat)
            If offered Is Nothing Then Continue For
            Dim first As String = offered.Split({vbCr, vbLf, vbNullChar}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
            If first IsNot Nothing Then found.Add(first.Trim())
        Next
        Dim result As New List(Of String)
        For Each address As String In found
            Dim full As String = address
            If pageAddress IsNot Nothing AndAlso Not address.StartsWith("data:", StringComparison.OrdinalIgnoreCase) Then
                Dim baseUri As Uri = Nothing, joined As Uri = Nothing
                If Uri.TryCreate(pageAddress, UriKind.Absolute, baseUri) AndAlso Uri.TryCreate(baseUri, address, joined) Then full = joined.ToString()
            End If
            If (full.StartsWith("http://", StringComparison.OrdinalIgnoreCase) OrElse full.StartsWith("https://", StringComparison.OrdinalIgnoreCase) OrElse
                full.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) AndAlso
               Not result.Contains(full, StringComparer.OrdinalIgnoreCase) Then result.Add(full)
        Next
        Return result
    End Function

    ' A drop format as text, whether the browser gave it as a string or as bytes
    Private Shared Function ReadDropText(data As IDataObject, dropFormat As String) As String
        Try
            If Not data.GetDataPresent(dropFormat) Then Return Nothing
            Dim value As Object = data.GetData(dropFormat)
            If TypeOf value Is String Then Return CStr(value)
            Dim stream = TryCast(value, MemoryStream)
            If stream Is Nothing Then Return Nothing
            Dim bytes As Byte() = stream.ToArray()
            Dim decoded As String
            If dropFormat.EndsWith("W") OrElse dropFormat.StartsWith("text/x-moz") OrElse dropFormat.StartsWith("application/x-moz") Then
                decoded = System.Text.Encoding.Unicode.GetString(bytes)
            ElseIf dropFormat = "HTML Format" Then
                decoded = System.Text.Encoding.UTF8.GetString(bytes)
            Else
                decoded = System.Text.Encoding.Default.GetString(bytes)
            End If
            Return decoded.TrimEnd(ChrW(0))
        Catch ex As Exception
            Return Nothing
        End Try
    End Function

    ' The picture at an address: downloaded, or read from a data: address
    Private Shared Async Function DownloadImageBytes(address As String) As Task(Of Byte())
        If address.StartsWith("data:", StringComparison.OrdinalIgnoreCase) Then
            Dim comma As Integer = address.IndexOf(","c)
            If comma < 0 OrElse Not address.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase) Then Return Nothing
            Return Convert.FromBase64String(address.Substring(comma + 1))
        End If
        Using request As New System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, address)
            request.Headers.UserAgent.ParseAdd($"AcornGameLoader/{APP_VERSION}")
            request.Headers.Accept.ParseAdd("image/png,image/jpeg,image/gif,image/bmp;q=0.9,*/*;q=0.5")
            Using reply = Await _webClient.SendAsync(request)
                reply.EnsureSuccessStatusCode()
                Return Await reply.Content.ReadAsByteArrayAsync()
            End Using
        End Using
    End Function

    ' A manual dropped on the info box is added for the game
    Private Sub RichTextBox1_DragEnter(sender As Object, e As DragEventArgs) Handles RichTextBox1.DragEnter
        e.Effect = DragDropEffects.None
        If Not _editModeEnabled OrElse Not e.Data.GetDataPresent(DataFormats.FileDrop) Then Return
        Dim files() As String = CType(e.Data.GetData(DataFormats.FileDrop), String())
        If files.Length = 1 AndAlso _allowedManualExtensions.Contains(Path.GetExtension(files(0)).ToLower()) Then e.Effect = DragDropEffects.Copy
    End Sub

    Private Sub RichTextBox1_DragDrop(sender As Object, e As DragEventArgs) Handles RichTextBox1.DragDrop
        If Not _editModeEnabled OrElse ListBox1.SelectedIndex = -1 Then
            MessageBox.Show("Please enable Edit Mode and select a game first!", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        Dim files() As String = CType(e.Data.GetData(DataFormats.FileDrop), String())
        If files.Length = 0 Then Return
        AddManual(ListBox1.SelectedItem.ToString(), files(0))
    End Sub

    ' ===== TAPE PLAYBACK =====

    Private Function IsTapePlaying() As Boolean
        Return uefPlayProcess IsNot Nothing AndAlso Not uefPlayProcess.HasExited
    End Function

    Private Sub ResetBlockLabels()
        LblTapeCounter.Text = "Block 0"
        LblZeroedBlock.Text = "Reset at Block 0"
        zeroedBlock = 0
        If _tapeProgress IsNot Nothing Then _tapeProgress.Value = 0
    End Sub

    ' Blocks are counted from 1 here; uefplay.py numbers them from 0, and after the
    ' last block its number equals the total, so the counter ends on "20 of 20"
    Private Function BlockText(block As Integer) As String
        Dim shown As Integer = If(totalBlocks > 0, Math.Min(block + 1, totalBlocks), block + 1)
        Return If(totalBlocks > 0, $"Block {shown} of {totalBlocks}", $"Block {shown}")
    End Function

    Private Sub UpdateTapeCounter(sender As Object, e As EventArgs)
        If IsTapePlaying() Then
            If totalBlocks = 0 Then totalBlocks = GetTotalBlocks()
            Dim playedBlock As Integer = GetCurrentBlock()
            LblTapeCounter.Text = BlockText(playedBlock)
            SetTapeProgress(playedBlock)
            If Not isStopped AndAlso _tapeInfoLabel IsNot Nothing AndAlso totalBlocks > 0 AndAlso _playingSeconds > 0 Then
                Dim share As Double = Math.Min(playedBlock, totalBlocks) / totalBlocks
                _tapeInfoLabel.Text = $"Playing: {CInt(Math.Floor(share * 100))}% of {totalBlocks} blocks, about {FormatDuration(_playingSeconds * (1 - share))} left. Eject to choose another game."
            End If
            ' A tape in parts stops by itself before each part, as the archive's titles need
            Dim stopFile As String = Path.Combine(Path.GetTempPath(), "tape_stop.txt")
            If File.Exists(stopFile) Then
                Dim part As Integer = 1
                Try
                    Integer.TryParse(File.ReadAllText(stopFile).Trim(), part)
                    File.Delete(stopFile)
                Catch ex As Exception
                    Debug.WriteLine($"Could not read the tape stop: {ex.Message}")
                End Try
                isStopped = True
                tapeCounterTimer.Stop()
                Dim nextCommand As String = If(_playingCommands IsNot Nothing AndAlso part >= 0 AndAlso part < _playingCommands.Count,
                                               _playingCommands(part), "the next command")
                If _tapeInfoLabel IsNot Nothing Then
                    _tapeInfoLabel.Text = $"Tape stopped for part {part + 1}. On the Atom type {nextCommand} and press RETURN, then SPACE, then press Play."
                End If
            End If
        Else
            ListBox1.Enabled = True
            RunDeleteTempFiles()
            BtnStop.Text = "Stop"
            tapeCounterTimer.Stop()
            If _tapeProgress IsNot Nothing AndAlso totalBlocks > 0 Then _tapeProgress.Value = 100
            If ListBox1.SelectedItem IsNot Nothing Then ShowTapeSummary(ListBox1.SelectedItem.ToString())
        End If
    End Sub

    Private Sub StartScrollingText(shownText As String)
        scrollText = shownText & "    "
        scrollIndex = 0
        If scrollText.Length > DISPLAY_CHARS Then
            scrollTimer.Start()
        Else
            scrollTimer.Stop()
            LblCurrentGame.Text = scrollText
        End If
    End Sub

    Private Sub ScrollTimer_Tick(sender As Object, e As EventArgs) Handles scrollTimer.Tick
        If scrollText.Length <= DISPLAY_CHARS Then
            LblCurrentGame.Text = scrollText
            scrollTimer.Stop()
            Return
        End If
        Dim loopedText As String = scrollText & scrollText.Substring(0, DISPLAY_CHARS)
        If scrollIndex + DISPLAY_CHARS > loopedText.Length Then scrollIndex = 0
        LblCurrentGame.Text = loopedText.Substring(scrollIndex, DISPLAY_CHARS)
        scrollIndex += 1
    End Sub

    Private Sub TerminateAllChildProcesses()
        tapeCounterTimer.Stop()
        For Each proc In _childProcesses.ToList()
            Try
                If proc IsNot Nothing AndAlso Not proc.HasExited Then proc.Kill()
            Catch ex As Exception
                Debug.WriteLine($"Error stopping process: {ex.Message}")
            End Try
        Next
        _childProcesses.Clear()
        If uefPlayProcess IsNot Nothing Then
            Try
                If Not uefPlayProcess.HasExited Then uefPlayProcess.Kill()
            Catch ex As Exception
                Debug.WriteLine($"Error stopping uefPlayProcess: {ex.Message}")
            Finally
                uefPlayProcess?.Dispose()
                uefPlayProcess = Nothing
            End Try
        End If
        RunDeleteTempFiles()
    End Sub

    Private Sub RunDeleteTempFiles()
        Dim tempFilesToDelete As String() = {
            Path.Combine(Path.GetTempPath(), "current_block.txt"),
            Path.Combine(Path.GetTempPath(), "total_blocks.txt"),
            Path.Combine(Path.GetTempPath(), "next_block.txt"),
            Path.Combine(Path.GetTempPath(), "tape_stop.txt"),
            Path.Combine(Path.GetTempPath(), "uef_control.txt"),
            Path.Combine(Path.GetTempPath(), "save_status.txt"),
            Path.Combine(Path.GetTempPath(), "save_control.txt")
        }
        For Each filePath In tempFilesToDelete
            Try
                If File.Exists(filePath) Then File.Delete(filePath)
            Catch ex As Exception
                Debug.WriteLine($"Failed to delete temp file {filePath}: {ex.Message}")
            End Try
        Next
    End Sub

    Private Sub Form1_FormClosing(sender As Object, e As FormClosingEventArgs) Handles MyBase.FormClosing
        SaveShownText()
        SaveLastGame()
        TerminateAllChildProcesses()
        If _gameFolderWatcher IsNot Nothing Then _gameFolderWatcher.Dispose()
    End Sub

    Private Sub BtnPlay_Click(sender As Object, e As EventArgs) Handles BtnPlay.Click
        If Not IsTapePlaying() Then
            If ListBox1.SelectedIndex = -1 Then
                MessageBox.Show("Please select a game first!", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Return
            End If
            Dim selectedGame As String = ListBox1.SelectedItem.ToString()
            Dim gameFile As String = Nothing
            If Not _gameFiles.TryGetValue(selectedGame, gameFile) OrElse Not File.Exists(gameFile) Then
                MessageBox.Show("Game file not found!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
                Return
            End If

            Try
                SaveShownText()
                If File.Exists(controlFilePath) Then File.Delete(controlFilePath)
                ' An archive title may be several files, played in turn with a stop between
                Dim tapeFiles As New List(Of String) From {gameFile}
                Dim fastLevel As Integer = FastLevelFor(selectedGame)
                Dim archived As AtomArchiveEntry = Nothing
                _playingCommands = Nothing
                If _archiveEntries.TryGetValue(selectedGame, archived) Then
                    tapeFiles = archived.Files
                    If Not archived.FastOk Then fastLevel = 0
                    _playingCommands = archived.Commands
                End If
                Dim startInfo As New ProcessStartInfo() With {
                    .FileName = Path.Combine(Application.StartupPath, "python", "python.exe"),
                    .Arguments = $"""{Path.Combine(Application.StartupPath, "uefplay.py")}"" " &
                                 String.Join(" ", tapeFiles.Select(Function(f) $"""{f}""")) &
                                 If(_currentSystem = "Atom", " --atom", "") & If(InvertSignal(), " --invert", "") &
                                 If(SineOutput(), " --sine", "") & If(LeaderShare() < 100, $" --leader {LeaderShare()}", "") &
                                 If(fastLevel > 0, $" --fast {fastLevel}", ""),
                    .UseShellExecute = False,
                    .CreateNoWindow = True,
                    .RedirectStandardError = True,
                    .RedirectStandardOutput = True
                }
                uefPlayProcess = Process.Start(startInfo)
                _childProcesses.Add(uefPlayProcess)
                AddHandler uefPlayProcess.ErrorDataReceived, Sub(s, args)
                                                                 If Not String.IsNullOrEmpty(args.Data) Then Debug.WriteLine("Python Error: " & args.Data)
                                                             End Sub
                AddHandler uefPlayProcess.OutputDataReceived, Sub(s, args)
                                                                  If Not String.IsNullOrEmpty(args.Data) Then Debug.WriteLine("Python Output: " & args.Data)
                                                              End Sub
                uefPlayProcess.BeginErrorReadLine()
                uefPlayProcess.BeginOutputReadLine()

                ' The list stays locked while the tape plays; Eject frees it
                ListBox1.Enabled = False
                tapeCounter = 0
                Dim summary As TapeSummary = TapeSummaryFor(selectedGame)
                totalBlocks = If(summary IsNot Nothing, summary.Blocks, 0)
                _playingSeconds = If(summary IsNot Nothing, summary.Seconds, 0)
                isStopped = False
                BtnStop.Text = "Stop"
                zeroedBlock = 0
                LblZeroedBlock.Text = "Reset at Block 0"
                If _tapeInfoLabel IsNot Nothing AndAlso summary IsNot Nothing Then
                    _tapeInfoLabel.Text = $"Playing: {summary.Blocks} blocks, about {FormatDuration(summary.Seconds)}. Eject to choose another game."
                End If
                tapeCounterTimer.Stop()
                tapeCounterTimer.Start()
                UpdateTapeCounter(Me, EventArgs.Empty)
            Catch ex As Exception
                MessageBox.Show($"Failed to start Python script: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error)
                tapeCounterTimer.Stop()
            End Try
        ElseIf isStopped Then
            File.WriteAllText(controlFilePath, "resume")
            isStopped = False
            BtnStop.Text = "Stop"
            tapeCounterTimer.Start()
            UpdateTapeCounter(Me, EventArgs.Empty)
        End If
    End Sub

    Private Sub BtnStop_Click(sender As Object, e As EventArgs) Handles BtnStop.Click
        If Not IsTapePlaying() Then
            MessageBox.Show("No game is currently playing.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        File.WriteAllText(controlFilePath, "pause")
        isStopped = True
        tapeCounterTimer.Stop()
    End Sub

    Private Async Sub BtnRewind_Click(sender As Object, e As EventArgs) Handles BtnRewind.Click
        If Not IsTapePlaying() Then
            MessageBox.Show("No game is currently playing.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        File.WriteAllText(controlFilePath, "pause")
        isStopped = True
        tapeCounterTimer.Stop()
        Await Task.Delay(100)
        Dim currentBlock As Integer = Math.Max(0, GetCurrentBlock() - 1)
        File.WriteAllText(controlFilePath, $"rewind:{currentBlock}")
        LblTapeCounter.Text = BlockText(currentBlock)
    End Sub

    Private Async Sub BtnFastForward_Click(sender As Object, e As EventArgs) Handles BtnFastForward.Click
        If Not IsTapePlaying() Then
            MessageBox.Show("No game is currently playing.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        File.WriteAllText(controlFilePath, "pause")
        isStopped = True
        tapeCounterTimer.Stop()
        Await Task.Delay(100)
        If File.Exists(nextBlockFilePath) Then
            Try
                Dim targetBlock As Integer = Integer.Parse(File.ReadAllText(nextBlockFilePath))
                File.WriteAllText(controlFilePath, $"jump:{targetBlock}")
                LblTapeCounter.Text = BlockText(targetBlock)
            Catch ex As Exception
                Debug.WriteLine($"Fast-forward error: {ex.Message}")
            End Try
        End If
    End Sub

    Private Sub BtnEject_Click(sender As Object, e As EventArgs) Handles BtnEject.Click
        If IsTapePlaying() Then
            File.WriteAllText(controlFilePath, "stop")
            Try
                If Not uefPlayProcess.HasExited Then uefPlayProcess.Kill()
            Catch ex As Exception
                Debug.WriteLine($"Error stopping process: {ex.Message}")
            Finally
                _childProcesses.Remove(uefPlayProcess)
                uefPlayProcess?.Dispose()
                uefPlayProcess = Nothing
            End Try
        End If
        isStopped = False
        ListBox1.Enabled = True
        tapeCounterTimer.Stop()
        totalBlocks = 0
        ResetBlockLabels()
        RunDeleteTempFiles()
        If ListBox1.SelectedItem IsNot Nothing Then ShowTapeSummary(ListBox1.SelectedItem.ToString())
    End Sub

    Private Sub BtnCounterReset_Click(sender As Object, e As EventArgs) Handles BtnCounterReset.Click
        zeroedBlock = GetCurrentBlock()
        LblZeroedBlock.Text = $"Reset at Block {zeroedBlock + 1}"
    End Sub

    Private Sub Jump_Click(sender As Object, e As EventArgs) Handles Jump.Click
        If Not IsTapePlaying() Then
            MessageBox.Show("No game is currently playing.", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        If zeroedBlock > 0 Then
            File.WriteAllText(controlFilePath, $"jump:{zeroedBlock}")
            LblTapeCounter.Text = BlockText(zeroedBlock)
        Else
            MessageBox.Show("No reset block position set. Use Counter Reset first.", "Information", MessageBoxButtons.OK, MessageBoxIcon.Information)
        End If
    End Sub

    Private Function GetCurrentBlock() As Integer
        Dim currentBlockFile As String = Path.Combine(Path.GetTempPath(), "current_block.txt")
        If Not File.Exists(currentBlockFile) Then Return 0
        Try
            Return Integer.Parse(File.ReadAllText(currentBlockFile))
        Catch
            Return 0
        End Try
    End Function

    Private Function GetTotalBlocks() As Integer
        If Not File.Exists(totalBlocksFilePath) Then Return 0
        Try
            Return Integer.Parse(File.ReadAllText(totalBlocksFilePath))
        Catch
            Return 0
        End Try
    End Function

    ' ===== GAME SAVES (savegame.py) =====

    Private Sub BtnSaveState_Click(sender As Object, e As EventArgs) Handles BtnSaveState.Click
        If ListBox1.SelectedIndex = -1 Then
            LblTapeStatus.Text = "No game selected"
            Return
        End If
        If isRecording Then
            File.WriteAllText(saveControlFile, "stop")
            isRecording = False
            BtnSaveState.Text = "Save"
            Return
        End If

        Dim selectedGame = ListBox1.SelectedItem.ToString()
        LblTapeStatus.Text = "Preparing to save game..."
        Application.DoEvents()
        Try
            If File.Exists(saveStatusFile) Then
                Try
                    File.Delete(saveStatusFile)
                Catch ex As IOException
                    Threading.Thread.Sleep(100)
                    File.Delete(saveStatusFile)
                End Try
            End If
            Dim startInfo As New ProcessStartInfo() With {
                .FileName = Path.Combine(Application.StartupPath, "python", "python.exe"),
                .Arguments = $"""{Path.Combine(Application.StartupPath, "savegame.py")}"" save ""{selectedGame}""",
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True
            }
            Dim saveProcess = Process.Start(startInfo)
            _childProcesses.Add(saveProcess)
            AddHandler saveProcess.OutputDataReceived, Sub(s, args)
                                                           If Not String.IsNullOrEmpty(args.Data) Then
                                                               Me.Invoke(Sub() LblTapeStatus.Text = "Status: " & args.Data)
                                                           End If
                                                       End Sub
            LblTapeStatus.Text = "Waiting for signal..."
            TimerSaveStatus.Start()
            isRecording = True
            BtnSaveState.Text = "Stop"
        Catch ex As Exception
            LblTapeStatus.Text = "Save failed to start: " & ex.Message
        End Try
    End Sub

    Private Sub BtnLoadState_Click(sender As Object, e As EventArgs) Handles BtnLoadState.Click
        If ListBox1.SelectedIndex = -1 Then
            LblTapeStatus.Text = "No game selected"
            Return
        End If
        Dim selectedGame = ListBox1.SelectedItem.ToString()
        Dim cleanName = New String(selectedGame.Where(Function(c) Char.IsLetterOrDigit(c) Or c = " " Or c = "_" Or c = "-").ToArray()).Trim()
        Dim saveDir = Path.Combine(Application.StartupPath, "Saves", cleanName)
        If Not Directory.Exists(saveDir) Then
            LblTapeStatus.Text = "No saves found for this game"
            Return
        End If

        Using openFileDialog As New OpenFileDialog()
            openFileDialog.InitialDirectory = saveDir
            openFileDialog.Filter = "Save games (*.wav)|*.wav"
            openFileDialog.Title = "Select game save to load"
            If openFileDialog.ShowDialog() <> DialogResult.OK Then Return
            Try
                If File.Exists(saveStatusFile) Then
                    Try
                        File.Delete(saveStatusFile)
                    Catch ex As IOException
                        Threading.Thread.Sleep(100)
                        File.Delete(saveStatusFile)
                    End Try
                End If
                LblTapeStatus.Text = "Preparing to load save..."
                Application.DoEvents()
                Dim startInfo As New ProcessStartInfo() With {
                    .FileName = Path.Combine(Application.StartupPath, "python", "python.exe"),
                    .Arguments = $"""{Path.Combine(Application.StartupPath, "savegame.py")}"" load ""{selectedGame}"" ""{openFileDialog.FileName}""",
                    .UseShellExecute = False,
                    .CreateNoWindow = True,
                    .RedirectStandardOutput = True,
                    .RedirectStandardError = True
                }
                Dim loadProcess = Process.Start(startInfo)
                _childProcesses.Add(loadProcess)
                AddHandler loadProcess.OutputDataReceived, Sub(s, args)
                                                               If Not String.IsNullOrEmpty(args.Data) Then
                                                                   Me.Invoke(Sub() LblTapeStatus.Text = "Status: " & args.Data)
                                                               End If
                                                           End Sub
                LblTapeStatus.Text = "Loading game save..."
                TimerSaveStatus.Start()
            Catch ex As Exception
                LblTapeStatus.Text = "Load failed to start: " & ex.Message
            End Try
        End Using
    End Sub

    Private Sub TimerSaveStatus_Tick(sender As Object, e As EventArgs) Handles TimerSaveStatus.Tick
        If Not File.Exists(saveStatusFile) Then Return
        Dim status As String = ""
        Try
            For attempt As Integer = 1 To 5
                Try
                    status = File.ReadAllText(saveStatusFile)
                    Exit For
                Catch ex As IOException When attempt < 5
                    Threading.Thread.Sleep(100)
                End Try
            Next
            status = status.ToLower()
            If status.StartsWith("recording_complete:") Then
                LblTapeStatus.Text = "Game saved successfully!"
                TimerSaveStatus.Stop()
                TimerResetStatus.Start()
                isRecording = False
                BtnSaveState.Text = "Save"
            ElseIf status.StartsWith("playback_complete") Then
                LblTapeStatus.Text = "Save loaded successfully!"
                TimerSaveStatus.Stop()
                TimerResetStatus.Start()
            ElseIf status.StartsWith("error:") Then
                LblTapeStatus.Text = "Error: " & status.Substring(6)
                TimerSaveStatus.Stop()
                TimerResetStatus.Start()
                isRecording = False
                BtnSaveState.Text = "Save"
            Else
                Select Case status
                    Case "waiting_for_signal"
                        LblTapeStatus.Text = "Waiting for signal..."
                    Case "signal_detected"
                        LblTapeStatus.Text = "Signal detected..."
                    Case "recording"
                        LblTapeStatus.Text = "Saving game..."
                    Case "processing"
                        LblTapeStatus.Text = "Processing save data..."
                    Case "playback_started"
                        LblTapeStatus.Text = "Loading save data..."
                    Case "no_signal_detected"
                        LblTapeStatus.Text = "No signal detected - try again"
                        TimerSaveStatus.Stop()
                        isRecording = False
                        BtnSaveState.Text = "Save"
                    Case Else
                        LblTapeStatus.Text = "Status: " & status
                End Select
            End If
        Catch ex As Exception
            LblTapeStatus.Text = "Error reading status"
            TimerSaveStatus.Stop()
            isRecording = False
            BtnSaveState.Text = "Save"
        End Try
    End Sub
End Class
