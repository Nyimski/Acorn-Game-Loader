Imports System.IO
Imports System.Text

' ===== THE ATOM SOFTWARE ARCHIVE =====
' The Atom Software Archive is a large AtoMMC collection. Its menu (the ASA\MNUG
' folder) names every title and holds a small script for each one saying how it
' is loaded on a real Atom. When the archive is anywhere inside the Atom games
' folder, AGL lists its titles from that menu, rather than every file in it, and
' turns each script into the commands to type and the files to put on the tape.
'
' MNUG\MENU1 holds lists of names: publishers, genres, categories, memory,
' ROMs, versions, joystick and collections, each name after the bytes &80 &00.
' MNUG\MENU2 holds one record per title: a byte with bit 7 set (bits 3 to 6 the
' genre, bits 0 to 2 the top of the title's number), the rest of the number, a
' byte with the publisher (bits 0 to 5) and memory (bits 6 and 7), a byte with
' the version (bits 0 to 4) and joystick (bits 5 and 6), a byte with the category
' (bits 0 to 2) and ROMs (bits 3 to 7), then any collections as bytes of &80 or
' more, then the title. MNUG\<number> is the loader for that title: 6502 code,
' then lines starting "CWD", run as commands, with bytes 0 to 6 marking what to
' do: 0 set TOP and RUN, 1 RUN, 2 stop, 3 set ?18, 4 type the rest of the line,
' 5 print a message, 6 stop.

Public Class AtomArchiveEntry
    Public Number As Integer
    Public Key As String = ""                 ' the name AGL knows the title by
    Public Title As String = ""
    Public Publisher As String = ""
    Public Genre As String = ""
    Public Memory As String = ""              ' empty for a standard Atom (6K+6K)
    Public Roms As String = ""                ' empty when no extra ROM is needed
    Public Joystick As String = ""
    Public Category As String = ""
    Public Collections As New List(Of String)
    Public Files As New List(Of String)       ' in the order they go on the tape
    Public TapeNames As New List(Of String)   ' the name stored in each file, as typed on the Atom
    Public TextPage As Integer = -1           ' ?18, when the title needs it changed
    Public Commands As New List(Of String)    ' what to type before each file plays
    Public AfterLoad As String = ""           ' what to type once the last file is in
    Public Messages As New List(Of String)    ' notes the archive shows when it loads
    Public FastOk As Boolean                  ' the fast loader can load it all and start it
    Public Folder As String = ""
    Public Readme As String = ""
    Public Standard As Boolean                ' runs on a 12K Atom with no extra ROMs or hardware

    ' Everything to type, in order, for the line under the tape controls
    Public ReadOnly Property CommandText As String
        Get
            Dim parts As New List(Of String)(Commands)
            If AfterLoad <> "" Then parts.Add(AfterLoad)
            Return String.Join(", then ", parts)
        End Get
    End Property

    Public ReadOnly Property Needs As String
        Get
            Dim parts As New List(Of String)
            If Memory <> "" Then parts.Add(Memory & " memory")
            If Roms <> "" Then parts.Add(Roms.Replace(",", " and ") & " ROM" & If(Roms.Contains(","), "s", ""))
            If Joystick = "JOYMMC" Then parts.Add("an AtoMMC joystick")
            If Category = "ROMS" Then parts.Add("RAM in the ROM area (it is a ROM image)")
            For Each hardware In AtomArchive.HardwareCollections
                If Collections.Contains(hardware) Then parts.Add(If(hardware = "SID", "a SID sound board", hardware))
            Next
            Return String.Join(", ", parts)
        End Get
    End Property

    ' Shown in the info box when the game has no info file of its own
    Public Function InfoText() As String
        Dim text As New StringBuilder()
        text.AppendLine("Title: " & Title)
        If Publisher <> "" Then text.AppendLine("Publisher: " & Publisher)
        If Genre <> "" Then text.AppendLine("Genre: " & Genre)
        If Needs <> "" Then text.AppendLine("Needs: " & Needs)
        If Joystick = "JOYKBD" OrElse Joystick = "BOTH" Then text.AppendLine("Joystick: works with a keyboard joystick")
        Dim packs = Collections.Where(Function(c) Not AtomArchive.HardwareCollections.Contains(c) AndAlso Not c.StartsWith("R:")).ToList()
        If packs.Count > 0 Then text.AppendLine("Collection: " & String.Join(", ", packs))
        text.AppendLine("Load: " & CommandText)
        If FastOk Then text.AppendLine("With fast load: " & If(TextPage >= 0, $"?18=#{TextPage:X2}, then ", "") & $"*RUN""{TapeNames(0)}""")
        text.AppendLine("About:")
        For Each message In Messages
            text.AppendLine(message)
        Next
        If Readme <> "" Then text.AppendLine(Readme)
        text.AppendLine("Source: Atom Software Archive")
        Return text.ToString()
    End Function
End Class

Public Class AtomArchive
    Public Shared ReadOnly HardwareCollections As String() = {"SID", "TUBE", "GODIL"}

    ' Where a standard 12K Atom has memory: block zero, the text space and the screen
    Private Shared ReadOnly StandardMemory As Integer(,) = {{&H0, &H400}, {&H2800, &H3C00}, {&H8000, &H9800}}

    ' The MNUG folder of an archive inside the games folder, or Nothing
    Public Shared Function FindMenu(gamesFolder As String) As String
        Try
            For Each folder In Directory.EnumerateDirectories(gamesFolder, "MNUG", SearchOption.AllDirectories)
                If File.Exists(Path.Combine(folder, "MENU1")) AndAlso File.Exists(Path.Combine(folder, "MENU2")) Then Return folder
            Next
        Catch ex As Exception
            Debug.WriteLine($"Could not look for the Atom Software Archive: {ex.Message}")
        End Try
        Return Nothing
    End Function

    ' The folder the whole archive sits in (the one holding ASA, MENU and LIB)
    Public Shared Function ArchiveTop(menuFolder As String) As String
        Return Path.GetDirectoryName(Path.GetDirectoryName(menuFolder))
    End Function

    Public Shared Function Load(menuFolder As String) As List(Of AtomArchiveEntry)
        Dim lists = ReadLists(ReadAtmData(Path.Combine(menuFolder, "MENU1")))
        Dim records As Byte() = ReadAtmData(Path.Combine(menuFolder, "MENU2"))
        Dim entries As New List(Of AtomArchiveEntry)
        Dim at As Integer = 0
        While at + 5 <= records.Length
            If records(at) < &H80 Then Exit While
            Dim entry As New AtomArchiveEntry() With {.Number = ((records(at) And 7) << 8) Or records(at + 1)}
            entry.Genre = Pick(lists, 1, (records(at) >> 3) And &HF)
            entry.Publisher = Pick(lists, 0, records(at + 2) And &H3F)
            Dim memory As Integer = records(at + 2) >> 6
            entry.Memory = If(memory = 0, "", Pick(lists, 3, memory))
            entry.Joystick = Pick(lists, 6, records(at + 3) >> 5)
            entry.Category = Pick(lists, 2, records(at + 4) And 7)
            Dim roms As Integer = records(at + 4) >> 3
            entry.Roms = If(roms = 0, "", Pick(lists, 4, roms))
            Dim position As Integer = at + 5
            While position < records.Length AndAlso records(position) >= &H80
                Dim collection As String = Pick(lists, 7, records(position) - &H80)
                If collection <> "" Then entry.Collections.Add(collection)
                position += 1
            End While
            Dim titleEnd As Integer = position
            While titleEnd < records.Length AndAlso records(titleEnd) < &H80
                titleEnd += 1
            End While
            entry.Title = Encoding.ASCII.GetString(records, position, titleEnd - position).Trim()
            at = titleEnd
            If entry.Title <> "" AndAlso ReadScript(menuFolder, entry) Then entries.Add(entry)
        End While
        Return entries
    End Function

    Private Shared Function Pick(lists As List(Of List(Of String)), list As Integer, index As Integer) As String
        If list < lists.Count AndAlso index >= 0 AndAlso index < lists(list).Count Then Return lists(list)(index)
        Return ""
    End Function

    ' The data of an ATM file, after its 22-byte header
    Private Shared Function ReadAtmData(filePath As String) As Byte()
        Dim raw As Byte() = File.ReadAllBytes(filePath)
        If raw.Length <= 22 Then Return Array.Empty(Of Byte)()
        Return raw.Skip(22).ToArray()
    End Function

    ' The name lists in MENU1: names follow &80 &00, and a list ends where the next
    ' name does not follow straight on
    Private Shared Function ReadLists(data As Byte()) As List(Of List(Of String))
        Dim lists As New List(Of List(Of String))
        Dim current As New List(Of String)
        Dim at As Integer = 0
        While True
            Dim found As Integer = -1
            For i As Integer = at To data.Length - 2
                If data(i) = &H80 AndAlso data(i + 1) = 0 Then
                    found = i
                    Exit For
                End If
            Next
            If found < 0 Then Exit While
            Dim nameEnd As Integer = found + 2
            While nameEnd < data.Length AndAlso data(nameEnd) >= 32 AndAlso data(nameEnd) < 127
                nameEnd += 1
            End While
            If nameEnd = found + 2 Then
                at = found + 2
                Continue While
            End If
            If current.Count > 0 AndAlso found <> at Then
                lists.Add(current)
                current = New List(Of String)
            End If
            current.Add(Encoding.ASCII.GetString(data, found + 2, nameEnd - found - 2))
            at = nameEnd
        End While
        If current.Count > 0 Then lists.Add(current)
        Return lists
    End Function

    ' Turns the title's loader script into files to play and commands to type.
    ' False if it can't be loaded from tape: a file is missing or isn't an ATM file.
    Private Shared Function ReadScript(menuFolder As String, entry As AtomArchiveEntry) As Boolean
        Dim scriptFile As String = Path.Combine(menuFolder, entry.Number.ToString())
        If Not File.Exists(scriptFile) Then Return False
        Dim data As Byte() = ReadAtmData(scriptFile)
        Dim start As Integer = IndexOf(data, Encoding.ASCII.GetBytes("CWD"))
        If start < 0 Then Return False

        Dim top As String = ArchiveTop(menuFolder)
        Dim folder As String = menuFolder
        Dim textPage As Integer = -1
        Dim steps As New List(Of (Kind As String, FilePath As String, Address As String))
        Dim finish As Integer = -1
        Dim finishLine As String = ""
        Dim at As Integer = start
        While at < data.Length
            Dim code As Byte = data(at)
            Select Case code
                Case 0, 1, 2, 6
                    finish = code
                    Exit While
                Case 3
                    If at + 1 < data.Length Then textPage = data(at + 1)
                    at += 2
                    Continue While
                Case 4
                    finishLine = ReadLine(data, at + 1, 13)
                    finish = 4
                    Exit While
                Case 5
                    Dim messageEnd As Integer = Array.IndexOf(data, CByte(0), at + 1)
                    If messageEnd < 0 Then messageEnd = data.Length
                    Dim message As String = Encoding.ASCII.GetString(data, at + 1, messageEnd - at - 1).Replace(vbLf, " ").Replace(vbCr, " ").Trim()
                    If message <> "" Then entry.Messages.Add(message)
                    at = messageEnd + 1
                    Continue While
            End Select
            Dim line As String = ReadLine(data, at, 13)
            at += line.Length + 1
            Dim words = line.Trim().Split({" "c}, StringSplitOptions.RemoveEmptyEntries)
            If words.Length = 0 Then Continue While
            Dim command As String = words(0).TrimStart("*"c).ToUpperInvariant()
            If command = "CWD" AndAlso words.Length > 1 Then
                folder = ChangeFolder(folder, top, words(1))
            ElseIf (command = "LOAD" OrElse command = "RUN") AndAlso words.Length > 1 Then
                steps.Add((command, Path.Combine(folder, words(1)), If(words.Length > 2, words(2), "")))
            Else
                Return False                ' something only the AtoMMC can do
            End If
        End While

        ' A final typed line that runs a file puts that file on the tape too
        If finish = 4 Then
            Dim words = finishLine.Trim().Split({" "c}, StringSplitOptions.RemoveEmptyEntries)
            If words.Length > 1 AndAlso (words(0).ToUpperInvariant() = "*RUN" OrElse words(0).ToUpperInvariant() = "*LOAD") Then
                steps.Add((words(0).TrimStart("*"c).ToUpperInvariant(), Path.Combine(folder, words(1)), If(words.Length > 2, words(2), "")))
                finishLine = ""
            End If
        End If
        If steps.Count = 0 Then Return False

        entry.Folder = folder
        entry.TextPage = textPage
        Dim allStandard As Boolean = True
        For index As Integer = 0 To steps.Count - 1
            Dim stepInfo = steps(index)
            Dim name As String = Nothing, load As Integer, length As Integer, run As Integer
            If Not ReadAtmHeader(stepInfo.FilePath, name, load, run, length) Then Return False
            entry.Files.Add(stepInfo.FilePath)
            entry.TapeNames.Add(name)
            Dim address As String = If(stepInfo.Address <> "", " " & stepInfo.Address.TrimStart("#"c), "")
            Dim typed As String
            If stepInfo.Kind = "RUN" Then
                typed = $"*RUN""{name}""{address}"
            ElseIf index = steps.Count - 1 AndAlso finish = 0 AndAlso address = "" AndAlso
                   load = If(textPage >= 0, textPage, &H29) * 256 Then
                typed = $"LOAD""{name}"""         ' BASIC's LOAD sets TOP, as the archive does
                entry.AfterLoad = "RUN"
            ElseIf index = steps.Count - 1 AndAlso finish = 0 Then
                ' it must load at its own address (data in front of the BASIC), so
                ' END sets TOP afterwards, as the archive's menu does
                typed = $"*LOAD""{name}""{address}"
                entry.AfterLoad = "END, then RUN"
            Else
                typed = $"*LOAD""{name}""{address}"
            End If
            If index = 0 AndAlso textPage >= 0 Then typed = $"?18=#{textPage:X2}, then " & typed
            entry.Commands.Add(typed)
            Dim placed As Integer = load
            If address <> "" AndAlso Not Integer.TryParse(stepInfo.Address.TrimStart("#"c), Globalization.NumberStyles.HexNumber, Nothing, placed) Then placed = load
            If Not InStandardMemory(placed, length) Then allStandard = False
        Next
        If finish = 1 Then entry.AfterLoad = "RUN"
        If finish = 4 AndAlso finishLine.Trim() <> "" Then entry.AfterLoad = finishLine.Trim()

        ' The fast loader starts a file the way *RUN does, or as LOAD then RUN does for BASIC
        ' A game in parts can too, when each part before the last is only loaded: the
        ' loader takes them all in turn, then starts the last as its command would
        Dim lastStep = steps(steps.Count - 1)
        entry.FastOk = steps.All(Function(s) s.Address = "") AndAlso
                       steps.Take(steps.Count - 1).All(Function(s) s.Kind = "LOAD") AndAlso
                       (steps.Count = 1 OrElse entry.Messages.Count = 0) AndAlso
                       (lastStep.Kind = "RUN" OrElse (finish = 0 AndAlso (entry.AfterLoad = "RUN" OrElse entry.AfterLoad = "END, then RUN")))
        ' A text space moved outside the standard memory needs more RAM too
        If textPage >= 0 AndAlso Not ((textPage >= &H28 AndAlso textPage < &H3C) OrElse (textPage >= &H80 AndAlso textPage < &H98)) Then allStandard = False
        entry.Standard = allStandard AndAlso entry.Memory = "" AndAlso entry.Roms = "" AndAlso entry.Category <> "ROMS" AndAlso
                         entry.Joystick <> "JOYMMC" AndAlso Not entry.Collections.Any(Function(c) HardwareCollections.Contains(c))

        Dim readme As String = Path.Combine(folder, "README.txt")
        If File.Exists(readme) Then
            Try
                entry.Readme = File.ReadAllText(readme).Trim()
            Catch ex As Exception
                Debug.WriteLine($"Could not read {readme}: {ex.Message}")
            End Try
        End If
        Return True
    End Function

    Private Shared Function ChangeFolder(folder As String, top As String, target As String) As String
        If target = "/" Then Return top
        Dim result As String = folder
        For Each part In target.Split({"/"c}, StringSplitOptions.RemoveEmptyEntries)
            If part = ".." Then
                result = If(Path.GetDirectoryName(result), result)
            Else
                result = Path.Combine(result, part)
            End If
        Next
        Return result
    End Function

    Private Shared Function InStandardMemory(load As Integer, length As Integer) As Boolean
        For region As Integer = 0 To StandardMemory.GetLength(0) - 1
            If load >= StandardMemory(region, 0) AndAlso load + length <= StandardMemory(region, 1) Then Return True
        Next
        Return False
    End Function

    Public Shared Function ReadAtmHeader(filePath As String, ByRef name As String, ByRef load As Integer,
                                         ByRef run As Integer, ByRef length As Integer) As Boolean
        Try
            If Not File.Exists(filePath) Then Return False
            Dim size As Long = New FileInfo(filePath).Length
            If size < 22 Then Return False
            Dim header(21) As Byte
            Using stream As FileStream = File.OpenRead(filePath)
                If stream.Read(header, 0, 22) < 22 Then Return False
            End Using
            length = header(20) Or (CInt(header(21)) << 8)
            If size < 22 + length Then Return False
            load = header(16) Or (CInt(header(17)) << 8)
            run = header(18) Or (CInt(header(19)) << 8)
            Dim nameEnd As Integer = Array.IndexOf(header, CByte(0), 0, 16)
            name = Encoding.Latin1.GetString(header, 0, If(nameEnd < 0, 16, nameEnd))
            Dim clean As New StringBuilder()
            For Each c As Char In name.ToUpperInvariant()
                If AscW(c) >= 32 AndAlso AscW(c) < 127 AndAlso c <> """"c Then clean.Append(c)
            Next
            name = clean.ToString().Trim()
            If name = "" Then name = Path.GetFileName(filePath).ToUpperInvariant()
            If name.Length > 13 Then name = name.Substring(0, 13)
            Return True
        Catch ex As Exception
            Return False
        End Try
    End Function

    Private Shared Function ReadLine(data As Byte(), start As Integer, ending As Byte) As String
        Dim lineEnd As Integer = Array.IndexOf(data, ending, start)
        If lineEnd < 0 Then lineEnd = data.Length
        Return Encoding.ASCII.GetString(data, start, lineEnd - start)
    End Function

    Private Shared Function IndexOf(data As Byte(), pattern As Byte()) As Integer
        For i As Integer = 0 To data.Length - pattern.Length
            Dim matched As Boolean = True
            For j As Integer = 0 To pattern.Length - 1
                If data(i + j) <> pattern(j) Then
                    matched = False
                    Exit For
                End If
            Next
            If matched Then Return i
        Next
        Return -1
    End Function
End Class
