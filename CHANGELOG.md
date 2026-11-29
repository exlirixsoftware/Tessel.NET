# Changelog

All notable changes to **Tessel.NET** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.6.0] - 2026-11-14

### Added

#### New custom control

| Control | Description |
| --- | --- |
| `ChatView` | A complete chat. Messages (`ChatMessage`, from a `ChatUser`) are grouped by author (`GroupInterval`) and separated by day ("Today", "Yesterday", weekday, date); `Layout` is `Bubbles` (yours on the right in colored bubbles, a messenger) or `Flat` (everything on the left with the author above, an assistant or a team chat). Text is Markdown: **bold**, *italic*, ~~strike~~, `code`, fenced code blocks (a `CodeBlock` with syntax colors and a copy button), lists, quotes, headings, rules, links (`LinkClicked`; http and https open in the browser), `@mentions` and `:emoji:` shortcodes. A message can quote another (`ReplyTo`; clicking the quote scrolls to it and flashes it), have `Attachments` (pictures are drawn, files are chips; `AttachmentClicked`), `Reactions` (chips with counts, click to toggle, `ToggleReaction`), a `Status` (sending, sent, delivered, read, failed with a "Retry" link), be pinned, edited (`IsEdited`), deleted (`IsDeleted`) or a system notice (`ChatMessage.System`). Quick answers (`Suggestions`) show as buttons under the last message. Streaming answers: append with `ChatMessage.Append` while `IsStreaming` is true (typing dots, then a cursor; only the last part of the text is rebuilt, at most every 50 ms), and `IsGenerating` turns the send button into a stop button (`StopRequested`). The list is virtualized, follows new messages while you are at the end (`AutoScroll`, `IsAtBottom`), counts messages of others that arrive while you are scrolled up (`UnreadCount`, a "New messages" line, a scroll-to-end button with a badge, `MarkAllRead`), shows who is typing (`TypingUsers`, `SetTyping`) and loads older messages when you reach the top (`HasMoreHistory`, `LoadOlderRequested`, `IsLoadingOlder`, `PrependMessages` keeps what you were looking at in place). The composer grows up to `MaxComposerLines`, sends with Enter (`SendOnEnter`; Shift+Enter is a new line), edits your last message with Up, cancels a reply or an edit with Esc, suggests people after `@` (`Users`), commands after `/` (`Commands`, with `ChatSubmitEventArgs.Command`) and emoji after `:`, has an emoji picker, takes files and pictures from the attach button, the clipboard (Ctrl+V) and drag and drop (`PendingAttachments`, `MaxAttachments`, `AttachRequested`), shows a character counter near `MaxLength` and binds with `DraftText`. Hovering a message shows react, reply and more; the same menu opens with a right click (copy, reply, edit, pin, delete; `MessageMenuOpening` adds your own items). `MessageSubmitted` lets you handle a message yourself (`Handled`), otherwise the view adds it; also `MessageEdited`, `MessageDeleting`, `ReactionToggled`, `SuggestionClicked`, `RetryRequested`, `UserTyping`. Options: `ShowAvatars`, `ShowAuthorNames`, `ShowTimestamps`, `TimestampFormat`, `ShowStatus`, `MaxContentWidth`, `IsReadOnly`, `AllowAttachments/Reactions/Editing/Deleting/Replies/Pinning`, `Title`, `Subtitle`, `HeaderContent`, `EmptyText`, `Placeholder`, and the brushes `IncomingBackground`, `IncomingForeground`, `OutgoingBackground`, `OutgoingForeground`. Methods: `AddMessage(s)`, `PrependMessages`, `RemoveMessage`, `Clear`, `ScrollToEnd`, `ScrollToMessage`, `FindMessages`, `StartReply`, `StartEditing`, `DeleteMessage`, `InsertText`, `Submit`, `FocusInput`. |
| `FloatingPanel` / `FloatingPanelHost` | Tool panels that float above the content of a window (an inspector, a console, a palette over a game viewport) without being windows of their own; `DockingManager` already floats a pane into a real window, this stays inside the host. A panel has a `Title`, a `Glyph` (like `DockPane`), `HeaderContent` for a small toolbar in the title bar, a place (`X`, `Y`) and a size (`Width`, `Height`), and buttons to minimize (`IsMinimized`: only the title bar shows, double click on it does the same), maximize (`CanMaximize`, `IsMaximized`: fills the host, the old size comes back), pin on top (`CanPin`, `IsPinned`) and close (`CanClose`, `Close()` asks through `Closing` first, then `IsOpen` is false and `Closed` is raised). Drag the title bar to move it (`CanMove`) and the eight edges and corners to resize it (`CanResize`, `MinWidth`, `MaxWidth`). The host (`FloatingPanelHost`, a panel) lays its children out: a child that is not a panel (the viewport) fills the host behind the panels. Clicking a panel brings it to the front (`Activate`, `ActivePanel`, `ActivePanelChanged`, `Activated`; the active panel has an accent border), pinned panels stay above the others, `KeepPanelsInside` never lets a title bar leave the host (also when the host gets smaller), `SnapToEdges` and `SnapDistance` snap a dragged panel to the edges of the host and of other panels, `Show` opens a panel (and adds it when it is not in the host), `Cascade` and `Tile` arrange the open panels, and `SaveLayout` / `RestoreLayout` keep places, sizes, states and order as text (panels are found by `PanelId`, `Name` or title). |
| `NodeEditor` | A node graph editor for visual scripting (the blueprints of a game engine, a shader graph, a workflow). It edits a `NodeGraph`; what the nodes do is up to your engine. **Model**: `NodeGraph` holds `GraphNode`s (title, `TypeId`, `Category`, position, collapsed state) with typed `GraphPort`s (flow ports for the order of execution, data ports with a `DataType`, an inline `DefaultValue` for unconnected inputs, `AllowMultiple`), `GraphConnection`s and `GraphComment` boxes. `CanConnect` and `Connect` apply the rules (output to input, flow to flow, `TypesCompatible` for data, no self connection, no data cycles unless `AllowDataCycles`); a single input or a flow output loses its old wire. Every change is undoable (`Undo`, `Redo`, `RunTransaction` for one step), `Changed` tells what happened, and `ConnectionsOf`, `ConnectionTo`, `FlowTargets`, `FindNodes` and `TopologicalOrder` let your engine read the graph. `GraphSerializer` saves and loads JSON (with the view); `NodeTemplate` and `NodeLibrary` describe the nodes the user can add. **Editor**: pan (middle or right button) and zoom around the cursor, grid, wires as curves colored by type, selection with click, Ctrl or Shift and a box, move with snapping, drag from a port to connect (drop on a node to use its first fitting port, pull a wire off an input to move it, drop on empty space to search for a node that fits and connect it), inline editing of values (click a boolean, double click a number or text), collapse, comment boxes that move their nodes and resize, a minimap, copy, cut, paste and duplicate (also between editors), align and distribute, a search to add nodes (Space, double click on empty space, context menu), context menus, tooltips for ports, nodes and wires, keyboard shortcuts, `IsReadOnly`, `ZoomToFit`, `CenterOn`. `GraphNode.IsActive` and `GraphConnection.IsActive` draw a glow, so a running graph can show where it is. **Reroute nodes**: a small dot that bends a wire (`GraphNode.CreateReroute`, `NodeGraph.InsertReroute`, `NodeEditor.AddReroute`; double click a wire to insert one). Its ports take the type of the wire that comes in (`NodeGraph.GetEffectiveType`), so the type rules, the colors and the cycle check see through chains of reroutes; flow wires can be rerouted too. **Sub-graphs**: `GraphNode.SubGraph` is a graph inside a node (`NodeGraph.OwnerNode` points back, `NodeTemplate.HasSubGraph` makes nodes with an empty one). The node shows an "open" button, a double click enters it (`NodeDoubleClicked` can handle it first), a breadcrumb bar at the top and Alt+Left go back, and each level remembers its view (`EnterSubGraph`, `ExitSubGraph`, `NavigateToDepth`, `ActiveGraph`, `SubGraphPath`, `ActiveGraphChanged`). `CollapseToSubGraph` / `CollapseSelectionToSubGraph` moves nodes into a new sub-graph node as one undo step: the wires that crossed the border become ports of the new node and `Graph.Inputs` and `Graph.Outputs` boundary nodes inside (your engine decides what they mean); the inner graph holds copies of the nodes. **Custom node content**: `GraphNode.Content` (or `ContentFactory`, or `NodeTemplate.ContentFactory`, found by `TypeId` for loaded nodes) puts any WPF control inside a node under its ports: a slider, a color picker, a preview. The editor hosts only the controls of nodes in view, scales them with the zoom, keeps them behind nodes that overlap them, disables them in a read-only editor and does not run editor shortcuts (Delete, Ctrl+C) for keys typed into them. `GraphNode.Data` holds values of your own that are saved with the node, and `NodeTemplate.Initializer` prepares every new node. Only what is in view is drawn (about 17 ms per frame while panning 1,500 nodes). Colors of types and categories (`TypeBrushes`, `CategoryBrushes`) and of the editor are properties and follow the light and dark theme. |
| `VirtualKeyboard` | An on-screen keyboard for touch screens and kiosks. The keys never take the keyboard focus, so a click or a touch types into the control that has it (a `TextBox`, the `CodeEditor`, anything that takes text input), or into `Target` when that is set (a control that is not focusable itself, like the `CodeEditor`, gets the keys in its first focusable child). Built-in layouts through `Layout`: `Qwerty` (US), `Qwertz` (German, with AltGr for `@`, `{`, `[`, `]`, `}`, `\`, `~`, `€`), `Azerty` (French) and `Numeric` (a number pad with the decimal separator of the culture), plus a symbols page that the `?123` key opens; `CustomLayout` takes a `KeyboardLayout` of your own made from `KeyboardKey.Character` (normal, shift and AltGr text, width) and `KeyboardKey.Special` (`KeyAction`: Shift, CapsLock, AltGr, Space, Backspace, Delete, Enter, Tab, Escape, arrows, Home, End, ...). Shift works for one key and a second quick tap turns Caps Lock on, a held key repeats, and the labels follow Shift, Caps Lock and AltGr. `KeyHeight` and `KeySpacing` set the size, `IsShiftActive`, `IsCapsLockActive` and `IsAltGrActive` tell the state, `Press` presses a key from code, `KeyPressed` is raised before a key is sent (set `Handled` to send it yourself or to use the keyboard without sending anything: `SendToFocusedElement`), and `VirtualKeyboard.SendText` and `SendKey` send text and keys to any element the same way. The keyboard puts the focus back on the control that had it if a click moved it. |

- `CodeEditor` **error strip** (`ShowErrorStrip`, on by default): a narrow strip between the minimap and the scroll bar that maps the whole text onto its height with a mark for every problem (colored by severity, an error wins over a warning on the same line), breakpoint, bookmark, changed line and find match, and a line for the caret. Hovering a mark shows its message (hovering an empty part shows the number of errors and warnings); clicking a mark selects the problem, clicking elsewhere goes to that line.
- `CodeEditor` **fold preview**: hovering the `...` of a folded region, or its fold button in the gutter, shows the hidden lines in a popup with line numbers and the colors of the editor (up to 28 lines, the common indentation cut off).
- `CodeEditor` **macro API**: record, build, play and save sequences of editor actions. `StartMacroRecording`, `StopMacroRecording` (returns the `EditorMacro`; also `LastMacro`, `MacroRecorded`, `IsRecordingMacro`, `MacroRecordingChanged`, a "Recording macro" mark in the status bar), `CancelMacroRecording` and `ToggleMacroRecording` record the keyboard, the context menu and the find panel (Ctrl+Shift+R starts and stops, Ctrl+Shift+P plays the last macro); the mouse is not recorded. Typing becomes `Text` steps, repeated commands one step with a count, and find, replace and go to line keep their settings; an accepted completion is recorded as its result. An `EditorMacro` is a list of `MacroStep`s you can also make in code (`Type`, `Command`, `Find`, `Replace`, `GoToLine`), clone, and save as JSON (`ToJson`, `FromJson`, `ListFromJson`). `PlayMacro(macro, repeat, untilFailure)` plays it (by name from `Macros` too) as one undo step and returns a `MacroPlayResult` (how many runs completed, whether and where it stopped); "until it fails" repeats until a step fails: a search finds nothing, up or down cannot reach another line, an edit changes nothing (`MaxMacroRuns` and `MacroTimeLimit` stop macros that never fail). The commands are the ones of the keyboard by name: `ExecuteCommand("LineDown")`, `CommandNames` lists about 70 (movements with a `Select` variant, deleting, indenting, comments, lines, case, folding, bookmarks, clipboard, find), and `CustomCommands` adds your own that macros can use.
- New **Chat** page: a messenger (bubbles, with options for flat layout, avatars, names, times, status, Enter, read only; a simulated Alice who types and answers, delivery status that turns to read, reactions, replies, older history in three pages, failed message with retry, mentions, commands, attachments) and a simulated assistant (flat layout, Markdown answers with code that stream in, stop button, quick answers, `/clear`, `/help`, `/code`).
- The Gallery **Code editor** page has an "Error strip" switch and a **Macros** card (record, play once, 10 times or until it fails, ready macros built in code, the steps and the JSON). A new **Floating panels** page shows an inspector, a hierarchy and a console floating over a viewport.
- New **Node editor** page: a sample graph in the style of a game engine (events, branches, a loop, math, vectors, a player) with a small interpreter that runs it and lights up the node and the wire it is at, buttons for undo, fit, comment, align, add node, reroute and collapse to sub-graph, and a log. The sample has a Greet function (a sub-graph the interpreter runs, with a value passed in through its ports), a Slider Value node with a live slider inside, and a reroute.
- New **Virtual keyboard** page: the keyboard with a layout picker and a key height slider typing into two text boxes, a second keyboard with a fixed `Target` for the code editor, and a hexadecimal pad made with a custom layout (one key handled through `KeyPressed`).

### Known limits of the chat

- Message text is not selectable with the mouse (use the "Copy text" menu item); code blocks are selectable.
- A mention of a person whose name has spaces is written with underscores (`@Bob_Marley`) and shown with spaces; Markdown tables and images are not rendered.
- The built-in texts (menu items, "Replying to", "Today", "Yesterday") are English and not configurable yet. There is no search box, use `FindMessages` and `ScrollToMessage`.
- Messages are expected oldest first; the order is not changed by the view.

### Known limits of the node editor

- Every graph level has its own undo history: Undo inside a sub-graph only affects that sub-graph. There is no "expand a sub-graph back into its parent" command yet (Undo after collapsing does it).
- Custom node content is real controls, so it is drawn above the wires (never above other nodes) and is not part of the minimap or of a saved graph; keep its values in `GraphNode.Data`.

### Fixed

- Copy, cut and paste in `CodeEditor` wait longer when another program holds the clipboard.

## [1.5.0] - 2026-11-14

Adds the `CodeEditor`: a complete code editor with a gutter, icons, a minimap, code folding, find and replace, diagnostics and completion. It is drawn by the control itself and has no dependencies. Backward compatible: applications that merge `ThemeResources` need no changes.

### Added

#### New custom control

| Control | Description |
| --- | --- |
| `CodeEditor` | An editor for source code on top of the existing highlighter (21 languages, `Syntax` takes a name, alias or extension, or `auto`). **Gutter**: line numbers (`ShowLineNumbers`), an icon column (`ShowGutterIcons`) for breakpoints, bookmarks, the debugger arrow and problem icons, fold buttons (`ShowFolding`), and colored bars for lines changed since the last save (`MarkSaved`). **Minimap** (`ShowMinimap`, `MinimapWidth`): a colored sketch of the whole text with a slider (drag it or click to scroll) and marks for problems, breakpoints and find matches. **Folding**: regions by brackets, indentation (Python, YAML), tags (XML, HTML), block comments and `#region`; folded lines show a `...` chip, `FoldAll`, `UnfoldAll`, `FoldLevel`, `Fold`, `Unfold`, `ToggleFold`, and the state follows the text while it is edited. **Editing**: undo and redo that restore the caret and selection (a typed word is one step), auto indent (one more after an opening bracket or a Python colon, split braces on Enter, closing brace moves left), auto close of brackets and quotes with type-over and wrapping of a selection, smart Backspace and Tab, indent and outdent of whole lines, line and block comment toggling, move and copy lines, delete, join and select lines, trim trailing whitespace, convert case and indentation, copy and cut of the whole line when nothing is selected, `IsOverwriteMode`, `IsReadOnly`, bracket matching with a highlight and a jump (`GoToMatchingBracket`). **View**: `WordWrap` with hanging indent, indent guides, `Rulers`, `ShowWhitespace`, current line highlight, `ScrollBeyondLastLine`, zoom with Ctrl+wheel, and an optional status bar (`ShowStatusBar`) with line, column, selection, language, tab size and line ending. **Find and replace** (Ctrl+F / Ctrl+H): case, whole word and regular expressions with `$1` groups, all matches highlighted, replace all as one undo step, plus **Go to line** (Ctrl+G, `line:column`). **Diagnostics**: `Diagnostics` takes `EditorDiagnostic`s (error, warning, info, hint) that get a squiggle, a gutter icon and a tooltip and follow the text. **Completion**: a list while typing a word or after a trigger character (Ctrl+Space always) filtered by fuzzy matching, with kind icons, documentation and snippets (`$0` marks the caret); `CompletionProvider` takes your own `ICompletionProvider`, the default `WordCompletionProvider` suggests the keywords of the language and the words of the text. All colors can be changed through brush properties and follow the light and dark theme. |

#### Editor API

- `Document` (`TextDocument`: a gap buffer with a line index, `Changed`, `Insert`, `Remove`, `Replace`, undo groups) is the text; `Text` binds two-way, `LoadFile` and `SaveFile` keep the line endings, and `IsModified` and `MarkSaved` follow the last save.
- Positions: lines and columns start at 1, offsets at 0. `CaretOffset`, `CaretLine`, `CaretColumn`, `Select`, `SelectRange`, `SelectedText`, `GoToLine`, `ScrollToLine`, `ScrollToCaret`, `FindMatchingBracket`.
- Gutter: `GutterMarkers` (`GutterMarker`: breakpoint, bookmark, execution point or your own icon), `ToggleBreakpoint`, `ToggleBookmark`, `GoToBookmark`, `SetExecutionLine`, `Breakpoints`, `BreakpointsChanged`, `GutterClicked`.
- Search: `Find`, `FindNext`, `FindPrevious`, `ReplaceCurrent`, `ReplaceAll`, `ShowFind`, `HideFind`, `FindText`, `ReplaceText`, `FindMatchCase`, `FindWholeWord`, `FindUseRegex`.
- Events: `TextChanged`, `CaretPositionChanged`.
- Keyboard: the usual shortcuts of Visual Studio Code (see the Gallery page), including the Ctrl+K chords, which also work on layouts where AltGr is needed for brackets.

#### Gallery

- New **Code editor** page: the editor with six samples, switches for every option, buttons for folding, find, replace, go to line, breakpoints, the debugger arrow, a small linter that fills the problem list, and a completion provider with snippets and members after a dot.

### Changed

- The assembly and package version is now `1.5.0` (`Directory.Build.props`).

### Fixed

- No bug fixes to features of 1.4.0 in this release.

### Known limits

- The editor needs a monospaced font and has one caret (no multiple carets or column selection). Text input from an input method (IME) is inserted when it is committed, without the composition shown in the text.
- Highlighting and folding are turned off for texts over 1.5 million characters (`CodeEditor.MaxHighlightLength`); they are computed in the background, so a very large text is colored a moment after it was changed.

## [1.4.0] - 2026-11-14

Adds the `Chart` control, the `Terminal` control, syntax highlighting with automatic detection of code, and the media controls `ImageViewer`, `VideoPlayer` and `MusicPlayer`. Backward compatible: applications that merge `ThemeResources` need no changes.

### Added

#### New custom controls

| Control | Description |
| --- | --- |
| `Terminal` | A console-style control: a scrolling, selectable output and a prompt line. It runs nothing itself; handle `CommandSubmitted` (`Command`, `Name`, `Arguments`) and answer with `Write`, `WriteLine`, `WriteInfo`, `WriteSuccess`, `WriteWarning` and `WriteError` (callable from any thread). Up and Down recall the `History` (`MaxHistory`), Ctrl+L clears, Ctrl+C with no selection cancels the line and raises `Interrupted`, and basic ANSI colors (`ESC[31m`, bold, 24-bit `ESC[38;2;r;g;bm`, `ESC[0m`) are shown. `Prompt`, `PromptBrush`, `InfoBrush`, `SuccessBrush`, `WarningBrush`, `ErrorBrush` (they follow the theme), `MaxLines`, `EchoCommands`, `AutoScroll`, `IsInputEnabled` (hides the prompt while a command runs), `Submit`, `Clear`, `GetText`, `InputText` and `FocusInput`. |
| `Chart` / `ChartSeries` | Charts for dashboards and reports: `Line`, `Area`, `Bar` (side by side), `StackedBar`, `Scatter`, `Pie` and `Donut`. Give it `Series` (each with `Values`, or `Points` for a scatter plot) and the `Categories` of the horizontal axis. A series can have its own `Kind`, `Brush` (theme resources work) and `IsVisible`, so columns, a line and an area can share one chart. Nice axes (steps of 1, 2 or 5 times a power of ten, or your own `Minimum`/`Maximum`), a grid, axis titles, a legend at the top, bottom or right (clicking a name hides that series or slice), tooltips with the values of every series at the pointer, value labels, smooth lines, markers, `BarGap`, the `InnerRadius` and `CenterText` of a donut, a palette of eight colors (`Palette` to change it), an entrance animation (`AnimationDuration`) and `PointClicked` (series, index, value, category). Gaps in the data (`null`, `NaN`) break the line, and an observable collection of values redraws the chart as it changes. |
| `CodeBlock` | Shows source code with syntax highlighting: keywords, types, functions, strings, numbers, comments, constants, attributes, tags and properties in the colors of a light or a dark palette that follows the theme (`CodeColors.Light`, `CodeColors.Dark`, or your own through `Colors`). `Syntax` takes a language name, alias or file extension (`csharp`, `C#`, `js`, `.py`), or `auto` to detect it from the code; `ResolvedLanguage` tells what was used. The code is selectable, has a header with the language and a Copy button (`CopyToClipboard`, `Copied`), optional `ShowLineNumbers` (`FirstLineNumber`), `WordWrap`, `TabSize` and scrolls when `MaxHeight` is set. |
| `SmartTextBlock` | A text block that finds the code in a text and shows it as highlighted code blocks between the paragraphs: fenced blocks (three backticks or tildes, with an optional language), and with `DetectCode` also paragraphs that look like code and blocks indented by four spaces. The language of every block is detected, `` `inline code` `` in the prose is monospaced, and the text can be selected. `Segments` lists the parts; `ShowCodeHeader`, `ShowLineNumbers`, `CodeMaxHeight` and `Colors` are passed to the code blocks. For chat messages, answers, documentation and logs. |
| `ImageViewer` | A photo viewer. Zoom with the mouse wheel around the pointer (or `ZoomIn`/`ZoomOut`/`ZoomBy`, `Zoom`, `MinZoom`, `MaxZoom`), drag to pan (the picture cannot leave the window), double-click to switch between fit and 100%. `FitMode` is `Fit`, `Fill`, `ActualSize` or `Custom` (`ScaleUpToFit` enlarges small pictures). Rotate left and right (`Rotation`), flip (`IsFlipped`) and `Reset`. `Source` is a file path, `Uri` or `ImageSource`; put several into `Images` for a gallery with `SelectedIndex`, a strip of thumbnails, next/previous (the arrow keys, Home/End, or the wheel with `WheelBehavior`) and a slideshow (`SlideshowInterval`, Space). A toolbar, an info line (size, zoom, position in the gallery) and copy to the clipboard are included; `ImageFailed` reports files that cannot be loaded. |
| `VideoPlayer` | A video (or audio) player on top of the Windows media engine: mp4, wmv, avi, mov, mkv and whatever else Windows plays. Play and pause by clicking the picture, a big play button, a seek bar, volume and mute, speed (0.5 to 2, `SpeedRatio`), a buffering indicator, `Position`, `Duration`, `State`, `HasVideo`, `VideoSize`, `Stretch`, `IsLooping` and `AutoPlay`. Full screen by double-click or F (`IsFullScreen`: the player is moved into a window and put back where it was). The controls and the title hide while the video plays and the mouse rests (`AutoHideDelay`, `ControlsVisible`). Keyboard: Space or K, Left/Right (5 s, Shift 30 s), J/L (10 s), Up/Down (volume), M, F, Esc, 0 to 9 (jump to 0% to 90%), comma and period (one frame while paused). `CaptureFrame()` takes a picture of the current frame; `MediaOpened`, `MediaEnded` and `MediaFailed` (with the reason in `Error`). |
| `MusicPlayer` / `MediaTrack` | A music player with a playlist: play, pause, previous and next, a seek bar, volume and mute, speed, the cover and the title and artist of the track, and the list (double-click a track). `Tracks` hold `MediaTrack`s (`Title`, `Artist`, `Album`, `Artwork`, `Duration`, `Source`); `AddFile`, `AddFiles` and `AddFolder` make them from files (a name like `03 - Artist - Title.mp3` becomes artist and title). `IsShuffle` plays every track once in a random order (the track you choose starts the shuffle), `Repeat` is `None`, `All` or `One`, a track that cannot be played raises `MediaFailed` and the player goes on (and gives up when none can be played), `TrackChanged`, `PlaylistEnded`, `CurrentTrack`, `CurrentIndex`, `PlayOrder`. Previous restarts a track that has played for more than three seconds. Keyboard: Space, Left/Right (5 s), Ctrl+Left/Right (previous and next track), Up/Down, M, S. |

#### Shared media API

- `MediaPlayerBase` is what `VideoPlayer` and `MusicPlayer` have in common: `Play`, `Pause`, `Stop`, `TogglePlayback`, `Seek`, `SeekBy`, `Position`, `Duration`, `State` (`PlaybackState`), `Volume`, `IsMuted`, `SpeedRatio`, `PositionText`, `DurationText` and `StateChanged`.
- `PlaybackQueue` is the order logic of a player on its own (next, previous, shuffle, repeat) for any list; `MediaTime.Format` formats times (`3:07`, `1:02:03`); `MediaTrack.IsAudioFile`, `IsVideoFile` and `IsMediaFile` tell which files a player can open.

#### Code detection and highlighting API

- `CodeLanguages.All` lists the 21 languages with highlighting: **C#, Java, JavaScript, TypeScript, Python, C, C++, Go, Rust, Kotlin, Swift, PHP, Ruby, SQL, HTML, XML (XAML, SVG, csproj), CSS, JSON, YAML, Bash and PowerShell**. `CodeLanguages.Find("c#")` finds a language by name, alias or extension, `FromFileName` by file name, and `CodeLanguage.Tokenize(code)` splits code into `CodeToken`s (start, length, `CodeTokenKind`) for your own renderer.
- `CodeDetector.Detect(text)` returns the most likely language, a `Confidence` and a `CodeScore` (how much the text looks like code rather than sentences); `LooksLikeCode(text)` answers yes or no and `Score(text)` gives the evidence for every language. It looks for the telltale constructs of each language (`using System;`, `def f(x):`, `fn main()`, `SELECT ... FROM`, `<?php`, `#!/bin/bash`...), at the characters and line endings, and at whether the lines read like sentences.
- `CodeDetector.Split(text)` splits a text into prose and code segments (`TextSegment`: kind, text, language, whether it was fenced); unfenced detection can be turned off.

#### Gallery

- New **Media** page: a photo viewer with five generated pictures (and a button for your own), a video player with a button for any file and for the Windows sample video (and a button that takes a picture of the current frame into the viewer), and a music player with five tones made on the fly (and buttons for your own files and folders).
- New **Charts & code** page: six kinds of charts with live data and a click readout, a `CodeBlock` with a sample in every language (and a switch to detect the language), and an editable text with a live `SmartTextBlock` that finds a fenced Python block, an unfenced C# paragraph, SQL and an indented YAML block. A **Terminal** card at the end of the page answers a few commands (`help`, `echo`, `date`, `colors`, `theme`, `clear`).

### Changed

- The assembly and package version is now `1.4.0` (`Directory.Build.props`).

### Fixed

- No bug fixes to features of 1.3.0 in this release.

## [1.3.0] - 2026-11-12

Adds `RangeSlider`, `NotificationHost`, the `CurveEditor`, and a set of dashboard, input and editor-shell controls. Backward compatible: applications that merge `ThemeResources` need no changes.

### Added

#### New custom controls

| Control | Description |
| --- | --- |
| `RangeSlider` | A slider with two thumbs that selects a range (`LowerValue` to `UpperValue` between `Minimum` and `Maximum`): a price filter, a trim range, a time window. The thumbs never cross; `MinimumRange` keeps them apart and `SnapInterval` snaps both values to a step. Drag a thumb, click the track to move the nearest thumb, or use the keyboard on the focused thumb (arrows = `SmallChange`, Page Up/Down = `LargeChange`, Home/End). Both values are two-way bindable, each thumb shows its value in a tooltip (`StringFormat`) and `RangeChanged` is raised on every change. Same thumb and track look as `Slider`. |
| `NotificationHost` | Stacks notifications (toasts) in a corner of the layout it is placed in, or over a whole window with `NotificationHost.Attach(window)`. `Show(title, message, severity, duration, actionText, action)` returns a `Notification` handle: change its `Title`, `Message` or `Severity` while it is visible ("Uploading 40%..."), `Close()` it, or listen to its `Closed` event, which reports why it went away (`Timeout`, `User`, `Action`, `Programmatic`). `Position` is one of six places (top/bottom, left/center/right), `MaxVisible` limits how many show at once and the rest wait in a queue (`PendingCount`), and `Clear()` closes everything. A bar under each notification counts down its time (`ShowProgress`) and pauses while the mouse is over it; `DefaultDuration` applies when none is given, and a zero or infinite duration keeps a notification until it is closed. An optional action button ("Undo") runs a callback and closes the notification. Notifications are `InfoBar`s, so they match `Snackbar`; use `Snackbar` for a quick fire-and-forget toast and `NotificationHost` when you need a position, a queue, actions or updates. |
| `CurveEditor` / `AnimationCurve` | A graph editor for a value over time: an easing curve for a UI animation, a volume envelope, a motion path. **Model:** `AnimationCurve` holds `Keys` (`CurveKey`: `Time`, `Value`, `Interpolation`, Bezier handles `InDx`/`InDy`/`OutDx`/`OutDy`, `IsSmooth`) and works without the control: `Evaluate(time)` gives the value at any time (flat before the first and after the last key), `Sample(n)` returns points for drawing or export, `AddKey` keeps the keys sorted, and `Changed` is raised after every edit. Each segment is `Linear`, `Step` or `Bezier`; `ApplyEasing(segment, CurveEasing)` and `AnimationCurve.FromEasing` provide the usual presets (`Ease`, `EaseIn`, `EaseOut`, `EaseInOut` and the three `Back` variants that dip or overshoot). Smooth keys compute their handles from their neighbors and stay flat at peaks, so the curve never overshoots its keys; dragging a handle makes it manual. **Editor:** drag keys (they cannot pass their neighbors), drag the two handles of the selected key (they stay inside their segment), double-click the graph to add a key, Delete removes the selected one (`MinimumKeys`, 2 by default). `MinTime`/`MaxTime`/`MinValue`/`MaxValue` set the visible range and `FitToCurve()` makes overshooting curves visible; the grid and its labels adapt to the range. `IsSnappingEnabled` with `SnapTime`/`SnapValue` snaps keys and handles; a readout shows the exact time and value while dragging. A playhead (`CurrentTime`, two-way, `ShowPlayhead`) is scrubbed on the strip above the graph and shows the curve's value there, so it can follow an `AnimationTimeline`. `ApplyEasingToSelected`, `SetSelectedInterpolation`, `SelectedKey`, `SelectKey`, `AddKey`, `DeleteSelectedKey`, `IsEditable` and `CurveChanged` drive it from your own UI. **Several keys:** Ctrl- or Shift-click toggles keys, dragging a box on the graph selects the keys inside it (Ctrl/Shift keeps the earlier selection), Ctrl+A selects all; `SelectedKeys`, `SelectKeys`, `SelectAll`, `ClearSelection` and `SelectionChanged` are available in code. Dragging moves every selected key together (they stop in front of unselected neighbors and keep their order), Delete removes them all, and easings and interpolations apply to every selected segment. **Zoom and pan:** Ctrl + mouse wheel zooms around the pointer (Ctrl+Shift: time only, Ctrl+Alt: value only; without Ctrl the wheel keeps scrolling the page), dragging with the middle button or with Space held pans, and `ZoomIn`, `ZoomOut`, `FitToCurve` and `ResetView` do the same from buttons. **Undo and redo:** every edit made in the editor (a drag of keys or handles, an added or deleted key, an easing, an interpolation) is one step; `Undo`, `Redo`, `ClearHistory`, `CanUndo`, `CanRedo`, `HistoryChanged`, `IsUndoEnabled` and `HistoryLimit` (100) are available, Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z work, undo brings back the same key objects and the selection, and assigning a new `Curve` starts a new history (edits made to the curve from code are not recorded). |
| `Sparkline` | A tiny chart without axes for dashboards, table cells and cards. `Values` is any list of numbers (an observable collection redraws it as it grows); `Kind` is `Line`, `Area` or `Bars` (negative bars use `NegativeBrush`). `IsSmooth` rounds the line, `ShowLastPoint` and `ShowExtremes` mark values, `Minimum`/`Maximum` fix the range. Non-numbers and nulls in the list are skipped. |
| `Gauge` / `GaugeRange` | A circular meter for a `Value` between `Minimum` and `Maximum` with a `Header`, a `Unit` and a `StringFormat`. `Ranges` add colored zones (the brushes can be theme resources) and the arc takes the color of the zone the value is in. The arc animates to a new value (`IsAnimated`); `StartAngle` and `SweepAngle` make half circles and other shapes; `Thickness` sets the arc width. |
| `CalendarHeatmap` | A year of days as colored squares, one column per week, like the contribution graph of GitHub. `Data` maps dates to values; `EndDate`, `WeekCount`, `FirstDayOfWeek`, `CellSize`, `CellSpacing`, `Levels`, `Maximum`, month and day labels and a "Less / More" legend are configurable. Hover shows a tooltip (`ToolTipFormat`), a click sets `SelectedDate` and raises `DayClicked`. |
| `AvatarGroup` | A row of overlapping `Avatar`s for a team or the viewers of a document, with a "+N" circle beyond `MaxVisible`. The items are names or objects read with `DisplayMemberPath`, `ImageMemberPath` and `PresenceMemberPath`; `AvatarSize` and `Overlap` set the look, and an observable `ItemsSource` is followed. |
| `Carousel` | Shows one item at a time and slides to the next: arrows, a dot indicator, the arrow keys, `IsLooping`, `TransitionDuration`, `SelectedIndex` (two-way) and `SelectedIndexChanged`. `AutoPlayInterval` turns the pages by itself and pauses while the mouse is over the carousel. Items are elements or are shown with an `ItemTemplate`. |
| `TagInput` | A text box that turns what you type into removable tags. Enter, Tab or a delimiter (comma, semicolon) adds a tag, pasted text with delimiters is split, Backspace in an empty box removes the last tag, and `Suggestions` are offered as you type (arrow keys and Enter choose). `AllowDuplicates`, `AllowCustomTags` (only suggestions), `MaxTags`, `IsReadOnly`, `TagAdded` and `TagRemoved`; `Tags` is a bindable observable collection. |
| `MentionBox` | A multi-line text box that offers people while you type: write `@` and a few letters, choose with the arrow keys and Enter (or a click) and `@Name ` is inserted at the caret. `Candidates` (names or objects with `DisplayMemberPath`), `Trigger` (`@` by default, so `#` works too), `MaxSuggestions`, `MentionInserted` and `GetMentions()` which returns the people mentioned in the text. |
| `CommandPalette` / `PaletteCommand` | The "go to anything" box of an editor. `CommandPalette.Attach(window, commands)` opens it with Ctrl+K (or any key you give), `CommandPalette.Show` opens it from code. Every word of the query must match the title, category or keywords, and letters may be skipped ("svas" finds "Save as"); the arrow keys choose, Enter runs, Escape or a click outside closes. Commands have a title, description, category, icon glyph, shortcut text and keywords, and can be disabled. `CommandPalette.Rank` exposes the search. |
| `PropertyGrid` | An inspector for any object, like the Properties panel of an editor: it lists the public properties grouped by category and edits them in place. Text, numbers (limits from `[Range]`), booleans, enums, colors and brushes (hex text with a swatch), dates and everything with a type converter get a suitable editor. `[DisplayName]`, `[Category]`, `[Description]`, `[ReadOnly]` and `[Browsable(false)]` shape what is shown; labels such as "FontSize" become "Font size". A search box filters the properties, `IsAlphabetical` and `ShowCategories` change the order and grouping, `EditorFactory` supplies your own editors, `PropertyValueChanged` reports edits, and objects that implement `INotifyPropertyChanged` update the editors live. |
| `GanttChart` / `GanttTask` | A project schedule: a column of task names and a bar for each task on a calendar with month and day headers, weekends, a line for today, progress, milestones (diamonds) and arrows for `DependsOn` (red when a task starts before its predecessor ends). Drag a bar to move it, drag its ends to resize it, drag the little triangle under the selected bar to set the progress (steps of 5%); Escape cancels a drag. `DayWidth`, `RowHeight` and `NameColumnWidth` size it, Ctrl + mouse wheel zooms, scroll bars and `ScrollToTask`, `ScrollToDate`, `FitAll`, `ZoomIn` and `ZoomOut` move the view. `SelectedTask`, `TaskChanged` (moved, resized, progress; with the old values), `TaskActivated`, `IsEditable`. |
| `DockingManager` / `DockPane` | The shell of an editor: tool panes docked to the left, right, top and bottom around a central `Document`. Several panes on one edge are tabs, GridSplitters resize the edges (`LeftSize`, `RightSize`, `TopSize`, `BottomSize`), and the menu of a tab moves a pane to another edge, floats it into a window of its own (closing that window docks it again) or hides it. `Dock`, `Float`, `Hide`, `Show`, `Activate`, `GetPanes`, `PaneClosed`, `PaneDocked`, `PaneFloatingChanged`, `LayoutChanged`, and `SaveLayout()` / `RestoreLayout()` remember the arrangement as text. |

#### Existing controls

- `Avatar` has a `Presence` property (`Online`, `Away`, `Busy`, `Offline`) that draws a status dot on its corner, sized to the avatar (`PresenceSize`).

#### Gallery

- The Animation page has a **Curve editor** card: edit the curve, select several keys, pick an easing or interpolation for the selected segments, snap to the grid, zoom and pan, undo and redo, scrub or play, and watch a ball follow the curve.
- The Feedback page has a **NotificationHost** card: a position selector, an Undo action, a live upload progress notification, a burst of eight that shows the queue, and Clear all.
- The Inputs page shows a **RangeSlider** price range (with a live "$200 – $650" label) in the Sliders card.
- New **Dashboards & tools** page with every control above: gauges with zones and a live slider, three sparklines, a year heat-map, avatars with presence and an avatar group you can add to, a carousel with auto play, tags and mentions, the command palette (also on Ctrl+K), a property inspector with a live preview, a Gantt chart you can drag and a docking shell with save and restore.

### Changed

- The assembly and package version is now `1.3.0` (`Directory.Build.props`).

### Fixed

- No bug fixes to features of 1.2.0 in this release.

## [1.2.0] - 2026-10-28

Adds the `Timeline` control and the `AnimationTimeline` editing control. This release is backward compatible: applications that merge `ThemeResources` need no changes.

### Added

#### New custom controls

| Control | Description |
| --- | --- |
| `Timeline` / `TimelineItem` | Chronological list of events (an activity feed, order tracking, a project history). Each entry has a marker on a connecting line, a `Header`, a description (the content), an optional `Timestamp` (any text, a date with `TimestampStringFormat`, or an element) and an optional `Icon` shown inside the marker (a dot when there is none). `Kind` colors the marker (`BadgeKind`: `Accent` by default, `Neutral`, `Success`, `Warning`, `Danger`, `Info`); `MarkerBrush` overrides it. `IsPending` shows an entry that has not happened yet as a hollow, dashed, faded marker. `Orientation` is `Vertical` (default) or `Horizontal`; `Layout` is `Standard` (all entries on one side, timestamps on the other) or `Alternate` (entries alternate between the two sides of the line). Horizontal timelines give each entry `ItemWidth` (default 200, `NaN` sizes to content), scroll sideways and respond to the mouse wheel. Timestamp columns are shared so the markers of a vertical timeline always line up. Works with `Items` and with `ItemsSource` (the data item is the content; bind `Header`, `Timestamp`, `Kind`, `Icon` with an `ItemContainerStyle`). Read-only `Side`, `Index`, `IsFirst` and `IsLast` are provided for custom templates. |
| `AnimationTimeline` | An editing timeline for video, audio and animation tools (a video editor, a pixel/sprite editor, a motion-graphics tool). Positions are whole frames, so one control covers both worlds: clips of many frames on a timecode ruler, or layers with one-frame cels and keyframe diamonds on a frame-number ruler. **Model:** `Tracks` of `AnimationTrack` (`Name`, `Brush`, `Height`, `IsVisible`, `IsLocked`, `Clips`) holding `AnimationClip`s (`Name`, `Start`, `Length`, `Brush`, `Thumbnail`, `IsKeyframe`, `IsSelected`, `Tag`, `Waveform`, `MediaStart`, `MediaLength`), plus `Markers` (`AnimationMarker`). All model classes raise `PropertyChanged`/`CollectionChanged` and the timeline redraws. **Time:** `FramesPerSecond` (default 24), `Duration` (frames), `CurrentFrame` (the playhead, two-way and clamped), `TimeDisplay` (`Timecode`, `Frames` or `Seconds`) and `FormatTime`. **Playback:** `Play`, `Pause`, `Stop`, `TogglePlayback`, `StepForward`/`StepBackward`, `PlaybackRate`, a loop region (`LoopStart`, `LoopEnd`, `IsLoopEnabled`; Shift-drag the ruler) and `FollowPlayhead`. **Editing with the mouse:** click or drag the ruler to scrub, click a marker to jump to it, click/Ctrl-click clips to select, drag a box on empty space to select every clip it touches (Ctrl/Shift keeps the current selection; clips of locked tracks are skipped), drag clips (also onto other tracks, several at once) and trim their edges, double-click a clip, Delete removes the selection. Dragged clips snap to the playhead, markers, the loop region and other clips' edges (`IsSnappingEnabled`); Escape cancels a drag; locked tracks cannot be edited and `IsEditable="False"` makes the timeline read-only. **Editing rules:** `PreventOverlap` stops clips at their neighbors (a dragged clip cannot jump over another clip, a trimmed edge stops at the next clip, a clip cannot be dropped on an occupied part of another track), `ConstrainToDuration` keeps clips inside `0..Duration`, and `AutoExtendDuration` grows `Duration` instead when a clip is moved, trimmed or added past the end. `AddClip(track, clip)` adds a clip under the same rules and returns `false` when there is no room. **Undo and redo:** every move, trim, delete and `AddClip` is recorded (`IsUndoEnabled`, `HistoryLimit` = 200); `Undo`, `Redo`, `ClearHistory`, `CanUndo`/`CanRedo`, `UndoDescription`/`RedoDescription` and `HistoryChanged` drive your own Edit menu, and Undo also restores an automatically extended `Duration`. `RecordHistory(description, undo, redo)` puts your own steps (a colour change, a split) on the same stack; replacing `Tracks` starts a new history. The transport bar has Undo and Redo buttons. **Waveforms:** `AnimationClip.Waveform` draws peak bars inside audio clips; `AnimationWaveform.FromSamples` and `FromPcm16` reduce raw audio to peaks. With `MediaLength` (the length of the source media in frames) and `MediaStart` (where in the media the clip begins) trimming scrolls the waveform instead of stretching it, a left trim advances `MediaStart`, and a clip cannot be trimmed beyond the start or the end of its media. **View:** `PixelsPerFrame` zoom (Ctrl + mouse wheel, `ZoomIn`/`ZoomOut`/`ZoomToFit`), horizontal and vertical scrolling that keeps the track names aligned, an adaptive ruler (seconds or frames depending on the zoom), `ShowTransport` (play, step, loop, snap and zoom buttons with a time display), `HeaderWidth`, `HeaderCorner` and a replaceable `TrackHeaderTemplate` (color bar, name, eye and lock toggles by default). **Events:** `CurrentFrameChanged`, `PlaybackStateChanged`, `SelectionChanged`, `ClipsMoved`, `ClipsResized` (both report old position/length/track), `ClipsDeleting` (cancelable), `ClipActivated` and `HistoryChanged`. Keyboard: Space, Left/Right (Ctrl = 10 frames), Home/End, Delete, Ctrl+A, Ctrl +/-, Ctrl+Z, Ctrl+Y / Ctrl+Shift+Z. |

#### Gallery

- The Navigation page has a **Timeline** card with a switch between the vertical, alternate, horizontal and horizontal alternate layouts, and a second one that builds a timeline from data with an "Add event" button.
- New **Animation** page with a video-editor example (five tracks, markers, a preview with the active clips, add/delete clip and marker buttons, waveforms on the audio tracks (one of them a trimmable part of a longer recording), switches for overlap prevention, keeping clips inside the project and growing the project automatically, a time-format switch and a live "last action" line) and a pixel-editor example (layers, one-frame cels, keyframe diamonds and a bouncing ball driven by the playhead).
- The Home page has a "What's new in 1.2" card.

### Changed

- The assembly and package version is now `1.2.0` (`Directory.Build.props`).
- The `Stepper` is still the control for progress through steps; for a plain list of past events use the new `Timeline` (the vertical `Stepper` remains available).

### Fixed

- No bug fixes to features of 1.1.0 in this release.

## [1.1.0] - 2026-10-04

Adds 15 new controls, styles for the remaining everyday WPF controls, and two upgrades to existing controls. This release is backward compatible: applications that merge `ThemeResources` need no changes.

### Highlights

- **Styles for `ListView`/`GridView`, `ToolBar`/`ToolBarTray`, `Frame` and plain `Window`.** Every common WPF control now follows the Tessel look.
- **Inputs:** `AutoSuggestBox`, `TimePicker`, `ColorPicker`, `RatingControl`.
- **Buttons:** `SplitButton`, `DropDownButton`, `ToggleSplitButton`, `Chip`.
- **Navigation:** `TabView`, `BreadcrumbBar`, `Pagination`, `Stepper`, `SegmentedControl`.
- **Popups and loading states:** `Flyout`, `TeachingTip`, `Skeleton`, a determinate `ProgressRing` and a progress state for `ContentDialog`.
- **Dialogs:** `MessageDialog`, `FileChooserDialog` and `FileSaverDialog`, built on a new reusable `FileBrowser` control.

### Added

#### Styles for more standard WPF controls

- `ListView`, `ListViewItem` and `GridViewColumnHeader`: list and grid-view (`ListView.View`) styling with the same hover/selection look as `ListBox`, resizable column headers and a header row that scrolls with the content.
- `ToolBar` and `ToolBarTray`: rounded bar with a drag grip and an overflow ("···") popup, plus styles for the buttons, toggle buttons and separators placed inside it (`ToolBar.ButtonStyleKey`, `ToggleButtonStyleKey`, `SeparatorStyleKey`).
- `Frame`: no built-in navigation chrome, just the hosted page.
- `Window`: plain WPF windows now pick up the background, foreground and font. `TesselWindow` keeps its own style.

#### New custom controls

| Control | Description |
| --- | --- |
| `AutoSuggestBox` | Text box with a drop-down of suggestions. Handle `TextChanged` (with `AutoSuggestionBoxTextChangeReason`: `UserInput`, `ProgrammaticChange`, `SuggestionChosen`) to update `ItemsSource`, and `QuerySubmitted` / `SuggestionChosen` to react. Up/Down move through the list, Enter submits, Escape closes. Supports `DisplayMemberPath`, `ItemTemplate`, `PlaceholderText`, `QueryIcon` and `ControlHelper.Header`. |
| `DropDownButton` | Button with a chevron that opens the `ContextMenu` set in `DropDownMenu` (`IsDropDownOpen` reflects its state). |
| `SplitButton` | Main-action button (normal `Click`/`Command`) with a separate chevron that opens `DropDownMenu`. |
| `ToggleSplitButton` | Like `SplitButton`, but the main part toggles `IsChecked` (accent colors when checked). |
| `Chip` | Compact tag or filter. `IsRemovable` shows an "x" and raises `Removed`; `IsSelectable` makes it toggle `IsChecked`; `Icon` adds a leading glyph. |
| `SegmentedControl` / `SegmentedItem` | Row of mutually exclusive options (a `ListBox`), with optional `Icon` per item. |
| `TabView` / `TabViewItem` | Document-style tabs: close button (also middle-click), drag to reorder (`CanReorderTabs`), "add tab" button (`AddTabButtonClick`, `IsAddTabButtonVisible`), `TabStripFooter`, `IsClosable`, `Icon`, horizontal scrolling of the strip. `TabCloseRequested` removes the tab unless `e.Cancel` is set. Works with `Items` and with a bound `ItemsSource` (an `IList`, ideally an `ObservableCollection`). |
| `BreadcrumbBar` / `BreadcrumbBarItem` | Path of clickable crumbs; the last one is the current location. `ItemClicked` gives the index and item. |
| `Pagination` | Previous/next buttons and a compact page strip with ellipses. `CurrentPage` (1-based, two-way), `PageCount`, `MaxVisiblePages`, `CurrentPageChanged`. |
| `Stepper` / `StepperItem` | Progress through steps, driven by `CurrentStep`; each step shows `Header`, `Description` and optional content. `StepState` (`Pending`, `Current`, `Completed`, `Error`) is computed; `IsError` marks a failed step. `Orientation="Vertical"` gives a timeline. |
| `TimePicker` | Hour / minute (/ AM-PM) columns in a drop-down. `SelectedTime` (`TimeSpan?`), `Is24Hour` (defaults to the culture), `MinuteIncrement`, `PlaceholderText`, `ControlHelper.Header`. |
| `ColorPicker` | Saturation/brightness field, hue strip, optional alpha strip and a hex box. `Color` (two-way), `IsAlphaEnabled`, `IsHexInputVisible`, `ColorChanged`. |
| `RatingControl` | Star rating with hover preview. `Value`, `MaxRating`, `IsReadOnly`, `IsClearEnabled`, `Caption`; arrow keys, Home/End and Delete work too. |
| `Flyout` | Light-dismiss popup with any content, anchored to `Target` (`Placement`: `Bottom`, `Top`, `Left`, `Right`; `StaysOpen`). Open with `IsOpen = true` or `ShowAt(element)`; `Opened`/`Closed` events. |
| `TeachingTip` | `Flyout` with an icon, title, subtitle, content, an action and a close button. `ActionButtonClick`, `CloseButtonClick`, `IsClosable`. |
| `Skeleton` | Shimmering placeholder for content that is loading (`IsActive`, `CornerRadius`, `IsCircle`). |
| `MessageDialog` | Ready-made message box on top of `ContentDialog`: title, message, optional icon (`MessageDialogIcon`: `Information`, `Success`, `Warning`, `Error`, `Question`) and standard buttons (`MessageDialogButtons`: `Ok`, `OkCancel`, `YesNo`, `YesNoCancel`, `RetryCancel`). `await MessageDialog.ShowAsync(...)` returns a `MessageDialogResult`; Escape returns the cancelling choice. `IsPrimaryDestructive`, custom button texts and extra `Details` content are supported. |
| `FileBrowser` | File system browser: places (Desktop, Documents, ..., This PC), back/forward/up, a clickable breadcrumb that turns into an editable path box, a sortable list (name, date modified, type, size) and a "New folder" button. **Search box** (`SearchText`): finds entries whose name contains the text in the open folder and all its subfolders (case-insensitive, up to 2000 results, results show their folder; Ctrl+F focuses it, Escape clears it, navigating clears it). **Thumbnail view** (`ViewMode`: `Details` or `Thumbnails`, switchable with the buttons next to the search box): tiles with an image preview for PNG, JPEG, GIF, BMP, TIFF and ICO files and a large icon for everything else; previews are decoded in the background, cached and limited to a few at a time (`FileEntry.Thumbnail`). Filtering with `FileFilter`, `Multiselect`, `FoldersOnly`, `ShowHidden`; loads folders asynchronously; `Navigate`, `GoUp`, `GoBack`, `GoForward`, `Refresh`, `SelectedEntries`, `DirectoryChanged`, `EntryActivated`. Keyboard: Enter, Backspace, Alt+Left/Right/Up, F5. |
| `FileChooserDialog` | Themed "Open" dialog shown inside the window. Pick one file, several files (`Multiselect`) or a folder (`SelectFolders`). Filters in the classic `"Images\|*.png;*.jpg\|All files\|*.*"` format or as `FileFilter` objects; `InitialDirectory`, `FilterIndex`, `ShowHiddenFiles`, `AllowNewFolder`, `CheckFileExists`. `await dialog.ShowAsync()` returns true when confirmed; read `FileName` / `FileNames`. Typed names (also several quoted names) are resolved against the open folder, typing a folder opens it. Includes the browser's search box and thumbnail view; `ViewMode` sets the initial view and holds the last one the user chose. |
| `FileSaverDialog` | Themed "Save as" dialog with a name box, file-type list and "New folder". `FileName` (suggested name in, full path out), `DefaultExtension` (falls back to the selected file type), `OverwritePrompt` (asks before replacing a file, on by default). Validates the folder and invalid characters. |

#### Existing controls

- `ContentDialog`: `DialogMaxWidth` (default 548) and `DialogWidth` make wide dialogs possible.
- `ProgressRing`: determinate mode. Set `IsIndeterminate="False"` and `Value` (with `Minimum`/`Maximum`, default 0-100) to draw a progress arc over a track.
- `ContentDialog`: progress state for long operations. `IsBusy` shows a progress bar and message and disables the primary and secondary buttons (close stays enabled); `ProgressValue`, `IsProgressIndeterminate`, `ProgressText` and `ReportProgress(percent, text)` drive it.

#### NuGet package

- `Tessel.NET` can be added from NuGet: `dotnet add package Tessel.NET`. `dotnet pack src/Tessel.NET -c Release` builds the package for `net10.0-windows` (WPF framework reference) with the XML documentation, README, icon, MIT license metadata, repository information and a `.snupkg` symbols package.

#### Gallery

- New **Navigation** page (breadcrumbs, tab view, pagination, segmented control, stepper).
- The Gallery shows the library version (read from the assembly) in the title bar and in Settings, and the Home page has a "What's new in 1.1" card with shortcuts to the new pages.
- New **Dialogs** page (message dialogs, file chooser, file saver and a standalone file browser).
- New demos on the Buttons (split/drop-down buttons, chips), Text & Input (auto-suggest, time picker, rating, color picker), Collections (`ListView`/`GridView`), Menus (`ToolBar`, `Frame`) and Feedback pages (flyout, teaching tip, skeleton, determinate progress ring, progress dialog).

### Changed

- The assembly and package version is now `1.1.0` (`Directory.Build.props`).
- `FileBrowser` has a minimum width of 600 so the path box, search box and view switch always fit.
- `Generic.xaml` and `Controls.xaml` merge the new template dictionaries (`Custom/Buttons`, `Popups`, `Pickers`, `Tabs`, `Wayfinding`, `Chips`, `Progress`, `ColorRating` and `Controls/ListView`, `ToolBar`). Nothing needs to change in applications that merge `ThemeResources`.
- `ProgressRing`'s template now reacts to `IsIndeterminate`; indeterminate rings look and spin exactly as before.
- `ContentDialog`'s template has an extra (initially collapsed) progress area; dialogs that do not use `IsBusy` look the same as before.

### Fixed

- `ToolBar`: a `ComboBox`, `TextBox`, `CheckBox` or `RadioButton` placed in a toolbar used the built-in WPF toolbar style (a white field with dark text in the dark theme) instead of the Tessel style. `ToolBar` assigns its own style keys to the items it hosts; these keys now point to the Tessel styles.

### Known limitations

- `BreadcrumbBar` does not collapse long paths into an overflow menu.
- `TeachingTip` has no pointer tail towards its target.
- `AutoSuggestBox.DisplayMemberPath` accepts simple property names only (no nested paths).
- `TabView` close and reorder need an `IList` when `ItemsSource` is used (an `ObservableCollection` is recommended).
- The file dialogs are Windows-oriented (drive letters, the Desktop/Documents/Downloads/Pictures/Music/Videos places) and have no details/preview pane.
- File search matches names only (no content search) and stops after 2000 results; thumbnails are shown for the picture formats WPF decodes natively (no WebP, SVG, PDF or video frames).
- `Stepper` covers both the stepper and the timeline use case (`Orientation="Vertical"`); there is no separate `Timeline` control.

## [1.0.0] - 2026-09-26

First public release of Tessel.NET, a modern, themeable UI framework for **WPF on .NET 10**.

### Highlights

- Light, Dark and System themes, switchable at runtime.
- Custom accent colors, or the Windows accent color.
- One merged dictionary (`ThemeResources`) restyles all standard WPF controls.
- 14 new custom controls, including a custom title-bar window, `NavigationView`, `ContentDialog` and `Snackbar`.
- MVVM helpers, value converters and a Segoe Fluent Icons glyph catalogue.
- `Tessel.Gallery`, a sample app that shows every control.

### Added

#### Theming

- `ThemeResources`: the `ResourceDictionary` to merge into `App.xaml`. It carries the color palette, typography and the styles of all standard controls, and exposes `Theme` and `Accent` properties.
- `AppTheme` enum: `System` (follows the Windows "app mode" setting), `Light` and `Dark`.
- `ThemeManager` static API:
  - `SetTheme(AppTheme)`
  - `SetAccent(Color?)`; passing `null` restores the built-in accent
  - `UseSystemAccent()`
  - `GetSystemTheme()` and `GetSystemAccentColor()`
  - `Theme`, `ActualTheme` and `Accent` properties
  - `ThemeChanged` event
- Base, Light and Dark palettes defined as resources. Use `DynamicResource` so values follow theme changes:
  - Surfaces: `Tessel.BackgroundBrush`, `Tessel.SurfaceBrush`, `Tessel.SurfaceAltBrush`, `Tessel.SubtleBrush`
  - Text: `Tessel.TextBrush`, `Tessel.TextSecondaryBrush`, `Tessel.TextTertiaryBrush`, `Tessel.TextDisabledBrush`
  - Strokes: `Tessel.BorderBrush`, `Tessel.BorderStrongBrush`
  - Control states: `Tessel.ControlBackgroundBrush`, `Tessel.ControlHoverBrush`, `Tessel.ControlPressedBrush`, `Tessel.InputBackgroundBrush`
  - Accent: `Tessel.AccentBrush`, `Tessel.AccentHoverBrush`, `Tessel.AccentPressedBrush`, `Tessel.AccentSubtleBrush`, `Tessel.OnAccentBrush`
  - Status: `Tessel.{Success,Warning,Danger,Info}Brush` and their `…SubtleBrush` variants
  - Effects: `Tessel.Shadow`, `Tessel.ShadowLarge`
  - Typography and shape: `Tessel.FontFamily`, `Tessel.IconFontFamily`, `Tessel.MonoFontFamily`, `Tessel.ControlCornerRadius`
- Text styles: `Tessel.Text.Display`, `.Title`, `.Subtitle`, `.BodyStrong`, `.Body`, `.Secondary`, `.Caption`, `.Code` and `.Icon`.

#### Custom controls

| Control | Description |
| --- | --- |
| `TesselWindow` | Window with a custom title bar and caption buttons. Properties: `TitleBarContent`, `TitleBarHeight`, `IconSize`, `ShowTitle`. |
| `NavigationView` | Side navigation with a collapsible pane (`IsPaneOpen`, `OpenPaneLength`, `CompactPaneLength`, `PaneTitle`, `PaneHeader`, `IsPaneToggleButtonVisible`), a menu list and a footer list. It hosts pages (`SelectedItem`, `Navigate(Type)`, `IsPageCacheEnabled`) and raises a selection-changed event with old and new item. `PageFactory` lets a DI container construct pages. |
| `NavigationViewItem` | Navigation entry with `Icon` and `TargetPageType`. Selecting it creates and caches the target page. |
| `NavigationViewItemHeader` | Non-focusable section header for the navigation menu. |
| `ContentDialog` | Modal dialog placed on the window's adorner layer. `Title`, `PrimaryButtonText`, `SecondaryButtonText`, `CloseButtonText`, `IsPrimaryButtonEnabled`, `IsPrimaryDestructive`. `ShowAsync(Window?)` returns a `ContentDialogResult` (`None`, `Primary` or `Secondary`). `Hide()` closes it. A button-click event args type allows cancelling the close. |
| `InfoBar` | Inline, persistent notification. `Title`, `Message`, `Severity` (`InfoBarSeverity`: `Informational`, `Success`, `Warning`, `Error`), `IsOpen`, `IsClosable`, `IsIconVisible`. `Content` is shown as an action area on the right. |
| `Snackbar` | Static helper for transient toasts stacked in the bottom-right corner of a window. `Snackbar.Show(title, message, severity, duration, owner)`. `DefaultDuration` is 4 seconds. A toast stays visible while the pointer is over it. |
| `NumberBox` | Numeric input with spin buttons. `Value`, `Minimum`, `Maximum`, `SmallChange`, `LargeChange`, `StringFormat`, `SpinButtonsVisibility`. |
| `ProgressRing` | Circular indeterminate progress indicator. `IsActive`, `Thickness`. |
| `ToggleSwitch` | On/off switch derived from `ToggleButton`. `OnContent`, `OffContent`. |
| `Card` | Headered container. `CornerRadius`, `IsElevated`. |
| `SettingsCard` | Settings row with `Icon`, `Header`, `Description` and a content slot. |
| `Badge` | Small status label. `Kind` (`BadgeKind`: `Neutral`, `Accent`, `Success`, `Warning`, `Danger`, `Info`) and `IsSolid`. |
| `Avatar` | Image or initials avatar. `DisplayName`, `ImageSource`, `IsColorFromName`. |
| `FontIcon` | Glyph icon from Segoe Fluent Icons or Segoe MDL2 Assets. `Glyph`, `Symbol`. |

#### Restyled standard WPF controls

All of the following are styled implicitly once `ThemeResources` is merged:

- **Buttons:** `Button`, `RepeatButton`, `ToggleButton`, `Hyperlink`
- **Selection:** `CheckBox`, `RadioButton`
- **Text input:** `TextBox`, `PasswordBox`, `RichTextBox`, `DatePickerTextBox`
- **Dropdowns and dates:** `ComboBox` (including editable mode), `Calendar`, `DatePicker`
- **Range and progress:** `Slider` (horizontal and vertical), `ProgressBar`
- **Scrolling:** `ScrollViewer`, `ScrollBar`
- **Collections:** `ListBox`, `DataGrid` (rows, cells, column headers and the column gripper), `TreeView`
- **Containers:** `TabControl`, `Expander`, `GroupBox`
- **Menus and popups:** `Menu`, `ContextMenu`, `MenuItem` (top-level and submenu variants), `Separator`, `ToolTip`
- **Other:** `Label`, `GridSplitter`, `StatusBar`

Button style variants: `Tessel.Button.Accent`, `Tessel.Button.Outline`, `Tessel.Button.Subtle`, `Tessel.Button.Danger`, `Tessel.Button.Icon` and `Tessel.Button.Link`.

#### Attached properties (`ControlHelper`)

| Property | Effect |
| --- | --- |
| `Header` | Label above the input |
| `PlaceholderText` | Hint shown while the input is empty |
| `Icon` | Leading icon (use `{tessel:Glyph Name}`) |
| `ShowClearButton` | Adds a button that clears the text |
| `CornerRadius` | Overrides the control's corner radius |
| `HoverBackground`, `PressedBackground` | Custom state colors for buttons |
| `MonitorPassword`, `PasswordLength` | Lets `PasswordBox` expose its length for bindings (clear button and placeholder) |

#### Icons and markup

- `Symbol` enum with 94 common Segoe Fluent Icons / Segoe MDL2 Assets glyphs.
- `{tessel:Glyph Name}` markup extension that resolves a `Symbol` to its glyph string.

#### Converters

- `BooleanToVisibilityConverter`
- `InverseBooleanConverter`
- `NullToVisibilityConverter`
- `EnumToBooleanConverter`
- `ColorToBrushConverter`
- `TreeViewItemIndentConverter`

#### MVVM helpers

- `ObservableObject`: base class implementing `INotifyPropertyChanged`.
- `RelayCommand`, `RelayCommand<T>` and `AsyncRelayCommand`: `ICommand` implementations.

#### XAML namespace

- All public namespaces map to a single XML namespace, `http://schemas.tessel.net/ui`, with the prefix `tessel`: `Tessel.NET.Controls`, `Converters`, `Helpers`, `Markup` and `Theming`.

#### Sample application

- `Tessel.Gallery` demonstrates every control, with these pages: Home, Buttons, Text & Input, Selection, Collections, Feedback, Layout, Menus & Tooltips, Colors & Type, Icons and Settings. The Settings page controls the theme and accent.

### Technical details

- Target framework: `net10.0-windows` (WPF).
- Nullable reference types enabled; implicit usings disabled; `LangVersion` is `latest`.
- XML documentation file generated for the library.
- Solution file: `Tessel.NET.slnx`.
- Package ID: `Tessel.NET`.
- Licensed under the [MIT License](LICENSE).

### Known limitations

- Windows only. The library depends on WPF and the Segoe Fluent Icons / Segoe MDL2 Assets fonts. On Windows 10, glyphs fall back to Segoe MDL2 Assets.

[Unreleased]: https://github.com/exlirixsoftware/Tessel.NET/compare/v1.6.0...HEAD
[1.6.0]: https://github.com/exlirixsoftware/Tessel.NET/compare/v1.5.0...v1.6.0
[1.5.0]: https://github.com/exlirixsoftware/Tessel.NET/compare/v1.4.0...v1.5.0
[1.4.0]: https://github.com/exlirixsoftware/Tessel.NET/compare/v1.3.0...v1.4.0
[1.3.0]: https://github.com/exlirixsoftware/Tessel.NET/compare/v1.2.0...v1.3.0
[1.2.0]: https://github.com/exlirixsoftware/Tessel.NET/compare/v1.1.0...v1.2.0
[1.1.0]: https://github.com/exlirixsoftware/Tessel.NET/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/exlirixsoftware/Tessel.NET/releases/tag/v1.0.0
