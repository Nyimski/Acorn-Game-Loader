Imports System.IO

' Settings for one system (Acorn Electron, BBC Model B or BBC Master): where its
' games, images, manuals and info are kept. Leaving a box blank uses that system's
' own folder in the app folder, for example ModelB\Games. A folder chosen here is
' used exactly as it is.
'
' settings.txt lines: 0 games, 1 images, 2 manuals, 3 remember last game, 4 last game,
' then InfoFolder= and the favourites, which are kept when saving.
Public Class SettingsForm
    Private Const INFO_FOLDER_PREFIX As String = "InfoFolder="

    Public Property SettingsFilePath As String = Path.Combine(Application.StartupPath, "ModelB", "Settings", "settings.txt")
    Public Property SystemName As String = "BBC Model B"
    Public Property SystemFolder As String = Path.Combine(Application.StartupPath, "ModelB")
    Public Property Saved As Boolean = False

    Private TxtInfoFolder As TextBox
    Private _existingLines As String() = {}

    Private Sub SettingsForm_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        Me.Text = $"Settings - {SystemName}"
        Me.Icon = Form1.Icon
        AddInfoRow()

        Label1.Text = $"Folders for the {SystemName}. Leave a box blank to use the {Path.GetFileName(SystemFolder)} folder in the app folder."
        Label1.Left = LblGamesFolder.Left
        Label1.MaximumSize = New Size(Me.ClientSize.Width - LblGamesFolder.Left * 2, 0)
        LblScreenshotsFolder.Text = "Images"
        TxtGamesFolder.PlaceholderText = Path.Combine(SystemFolder, "Games")
        TxtScreenshotsFolder.PlaceholderText = Path.Combine(SystemFolder, "Images")
        TxtManualsFolder.PlaceholderText = Path.Combine(SystemFolder, "Manuals")
        TxtInfoFolder.PlaceholderText = Path.Combine(SystemFolder, "Info")
        ChkRememberLastGame.Checked = True

        If File.Exists(SettingsFilePath) Then
            _existingLines = File.ReadAllLines(SettingsFilePath)
            If _existingLines.Length > 0 Then TxtGamesFolder.Text = _existingLines(0)
            If _existingLines.Length > 1 Then TxtScreenshotsFolder.Text = _existingLines(1)
            If _existingLines.Length > 2 Then TxtManualsFolder.Text = _existingLines(2)
            Dim rememberLastGame As Boolean
            If _existingLines.Length > 3 AndAlso Boolean.TryParse(_existingLines(3), rememberLastGame) Then
                ChkRememberLastGame.Checked = rememberLastGame
            End If
            Dim infoLine As String = _existingLines.Skip(5).FirstOrDefault(Function(l) l.StartsWith(INFO_FOLDER_PREFIX))
            If infoLine IsNot Nothing Then TxtInfoFolder.Text = infoLine.Substring(INFO_FOLDER_PREFIX.Length)
        End If
    End Sub

    ' The designer has no Info row, so one is added below Images
    Private Sub AddInfoRow()
        Dim rowGap As Integer = TxtScreenshotsFolder.Top - TxtManualsFolder.Top
        Dim infoLabel As New Label() With {.Text = "Info", .AutoSize = True,
            .Location = New Point(LblScreenshotsFolder.Left, LblScreenshotsFolder.Top + rowGap)}
        TxtInfoFolder = New TextBox() With {.Size = TxtScreenshotsFolder.Size,
            .Location = New Point(TxtScreenshotsFolder.Left, TxtScreenshotsFolder.Top + rowGap)}
        Dim browseInfo As New Button() With {.Text = "Browse", .Size = BtnBrowseScreenshots.Size,
            .Location = New Point(BtnBrowseScreenshots.Left, BtnBrowseScreenshots.Top + rowGap)}
        AddHandler browseInfo.Click, Sub(s, args) BrowseInto(TxtInfoFolder)
        Me.Controls.AddRange(New Control() {infoLabel, TxtInfoFolder, browseInfo})

        ChkRememberLastGame.Top = TxtInfoFolder.Bottom + 18
        BtnSave.Top = ChkRememberLastGame.Top
        Me.ClientSize = New Size(Me.ClientSize.Width, BtnSave.Bottom + 16)
    End Sub

    Private Sub BrowseInto(target As TextBox)
        Using folderDialog As New FolderBrowserDialog()
            If target.Text.Trim() <> "" AndAlso Directory.Exists(target.Text.Trim()) Then folderDialog.SelectedPath = target.Text.Trim()
            If folderDialog.ShowDialog() = DialogResult.OK Then target.Text = folderDialog.SelectedPath
        End Using
    End Sub

    Private Sub BtnBrowseGames_Click(sender As Object, e As EventArgs) Handles BtnBrowseGames.Click
        BrowseInto(TxtGamesFolder)
    End Sub

    Private Sub BtnBrowseScreenshots_Click(sender As Object, e As EventArgs) Handles BtnBrowseScreenshots.Click
        BrowseInto(TxtScreenshotsFolder)
    End Sub

    Private Sub BtnBrowseManuals_Click(sender As Object, e As EventArgs) Handles BtnBrowseManuals.Click
        BrowseInto(TxtManualsFolder)
    End Sub

    Private Sub BtnSave_Click(sender As Object, e As EventArgs) Handles BtnSave.Click
        Dim lines As New List(Of String) From {
            TxtGamesFolder.Text.Trim(),
            TxtScreenshotsFolder.Text.Trim(),
            TxtManualsFolder.Text.Trim(),
            ChkRememberLastGame.Checked.ToString(),
            If(_existingLines.Length > 4, _existingLines(4), "")
        }
        If TxtInfoFolder.Text.Trim() <> "" Then lines.Add(INFO_FOLDER_PREFIX & TxtInfoFolder.Text.Trim())
        ' Favourites and anything else after the first five lines are kept
        lines.AddRange(_existingLines.Skip(5).Where(Function(l) Not l.StartsWith(INFO_FOLDER_PREFIX)))
        Try
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFilePath))
            File.WriteAllLines(SettingsFilePath, lines)
        Catch ex As IOException
            MessageBox.Show($"Could not save the settings: {ex.Message}", "Settings", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End Try
        Saved = True
        MessageBox.Show("Settings saved successfully!", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information)
        Me.Close()
    End Sub
End Class
