# Tessel.NET

A modern, themeable UI framework for **WPF on .NET 10**.

- Light, dark and system themes, switchable at runtime
- Custom accent colors (or the Windows accent)
- Restyled standard WPF controls — merge one dictionary and they're all styled
- Custom controls: `TesselWindow`, `NavigationView`, `ContentDialog`, `Snackbar`, `InfoBar`, `Card`, `SettingsCard`, `ToggleSwitch`, `NumberBox`, `ProgressRing`, `Badge`, `Avatar`, `FontIcon`, `AutoSuggestBox`, `TimePicker`, `ColorPicker`, `RatingControl`, `SplitButton`, `DropDownButton`, `ToggleSplitButton`, `Chip`, `SegmentedControl`, `TabView`, `BreadcrumbBar`, `Pagination`, `Stepper`, `Flyout`, `TeachingTip`, `Skeleton`, `MessageDialog`, `FileBrowser`, `FileChooserDialog`, `FileSaverDialog`, `Timeline`, `AnimationTimeline`
- MVVM helpers: `ObservableObject`, `RelayCommand`, `RelayCommand<T>`, `AsyncRelayCommand`
- Converters: bool/null → Visibility, inverse bool, enum ↔ bool, color → brush

```
Tessel.NET.slnx
├── src/Tessel.NET            the library
└── samples/Tessel.Gallery   a demo app showing every control
```

Run the gallery:

```bash
dotnet run --project samples/Tessel.Gallery
```

## Getting started

Install the [NuGet package](https://www.nuget.org/packages/Tessel.NET) in a WPF project that targets `net10.0-windows`:

```bash
dotnet add package Tessel.NET
```

or add it to the project file:

```xml
<PackageReference Include="Tessel.NET" Version="1.6.0" />
```

(To work with the source instead, reference `src/Tessel.NET/Tessel.NET.csproj`.) Then merge the theme into `App.xaml`:

```xml
<Application xmlns:tessel="http://schemas.tessel.net/ui" ...>
    <Application.Resources>
        <ResourceDictionary>
            <ResourceDictionary.MergedDictionaries>
                <tessel:ThemeResources Theme="System" Accent="#4F46E5" />
            </ResourceDictionary.MergedDictionaries>
        </ResourceDictionary>
    </Application.Resources>
</Application>
```

If you want the custom title bar, derive your windows from `TesselWindow`:

```xml
<tessel:TesselWindow x:Class="MyApp.MainWindow"
                     xmlns:tessel="http://schemas.tessel.net/ui" ...>
```

```csharp
public partial class MainWindow : TesselWindow { ... }
```

## Theming

```csharp
ThemeManager.SetTheme(AppTheme.Dark);          // Light, Dark or System
ThemeManager.SetAccent(Color.FromRgb(0, 120, 212));
ThemeManager.SetAccent(null);                  // back to the built-in accent
ThemeManager.UseSystemAccent();                // Windows accent color
ThemeManager.ThemeChanged += (_, _) => { ... };
```

Every color is a resource. Use `DynamicResource` so it follows theme changes:

| Resource | Use |
| --- | --- |
| `Tessel.BackgroundBrush`, `Tessel.SurfaceBrush`, `Tessel.SurfaceAltBrush`, `Tessel.SubtleBrush` | window, cards, layers |
| `Tessel.TextBrush`, `Tessel.TextSecondaryBrush`, `Tessel.TextTertiaryBrush`, `Tessel.TextDisabledBrush` | text |
| `Tessel.BorderBrush`, `Tessel.BorderStrongBrush` | strokes |
| `Tessel.ControlBackgroundBrush`, `Tessel.ControlHoverBrush`, `Tessel.ControlPressedBrush`, `Tessel.InputBackgroundBrush` | control states |
| `Tessel.AccentBrush`, `Tessel.AccentHoverBrush`, `Tessel.AccentPressedBrush`, `Tessel.AccentSubtleBrush`, `Tessel.OnAccentBrush` | accent |
| `Tessel.{Success,Warning,Danger,Info}Brush` and `…SubtleBrush` | status colors |
| `Tessel.Shadow`, `Tessel.ShadowLarge` | drop shadow effects |
| `Tessel.FontFamily`, `Tessel.IconFontFamily`, `Tessel.MonoFontFamily`, `Tessel.ControlCornerRadius`, … | typography & shape |

Text styles: `Tessel.Text.Display`, `.Title`, `.Subtitle`, `.BodyStrong`, `.Body`, `.Secondary`, `.Caption`, `.Code`, `.Icon`.

## Styled standard controls

Button, RepeatButton, ToggleButton, Hyperlink, CheckBox, RadioButton, TextBox, PasswordBox, RichTextBox, ComboBox, Slider, ProgressBar, ScrollViewer/ScrollBar, ListBox, ListView (with `GridView`), TabControl, Expander, GroupBox, Menu, ContextMenu, MenuItem, Separator, ToolTip, DataGrid, TreeView, Calendar, DatePicker, ToolBar/ToolBarTray, Label, GridSplitter, StatusBar, Frame, Window.

Button variants: `Tessel.Button.Accent`, `.Outline`, `.Subtle`, `.Danger`, `.Icon`, `.Link`.

### Attached properties (`tessel:ControlHelper`)

| Property | Applies to | Effect |
| --- | --- | --- |
| `Header` | TextBox, PasswordBox, ComboBox, DatePicker, NumberBox | label above the input |
| `PlaceholderText` | TextBox, PasswordBox, ComboBox | hint shown while empty |
| `Icon` | buttons, TextBox, PasswordBox | leading icon (`{tessel:Glyph Search}`) |
| `ShowClearButton` | TextBox, PasswordBox | "x" button that clears the text |
| `CornerRadius` | most controls | overrides the corner radius |
| `HoverBackground`, `PressedBackground` | buttons | custom state colors |

```xml
<TextBox tessel:ControlHelper.Header="Email"
         tessel:ControlHelper.PlaceholderText="name@example.com"
         tessel:ControlHelper.Icon="{tessel:Glyph Mail}"
         tessel:ControlHelper.ShowClearButton="True" />
```

## Custom controls

```xml
<!-- Navigation: items with TargetPageType create (and cache) that page when selected -->
<tessel:NavigationView PaneTitle="My App">
    <tessel:NavigationView.MenuItems>
        <tessel:NavigationViewItem Content="Home" Icon="{tessel:Glyph Home}" TargetPageType="{x:Type pages:HomePage}" />
        <tessel:NavigationViewItemHeader Content="Section" />
    </tessel:NavigationView.MenuItems>
    <tessel:NavigationView.FooterMenuItems>
        <tessel:NavigationViewItem Content="Settings" Icon="{tessel:Glyph Settings}" TargetPageType="{x:Type pages:SettingsPage}" />
    </tessel:NavigationView.FooterMenuItems>
</tessel:NavigationView>

<tessel:Card Header="Profile" IsElevated="True">...</tessel:Card>
<tessel:SettingsCard Header="Notifications" Description="…" Icon="{tessel:Glyph Ringer}">
    <tessel:ToggleSwitch IsChecked="True" />
</tessel:SettingsCard>
<tessel:InfoBar Severity="Warning" Title="Heads up" Message="…" />
<tessel:NumberBox Minimum="0" Maximum="100" Value="{Binding Quantity}" />
<tessel:ProgressRing IsActive="{Binding IsBusy}" />
<tessel:Badge Content="New" Kind="Success" />
<tessel:Avatar DisplayName="Ada Lovelace" />
<tessel:FontIcon Symbol="Save" />
```

Plug a DI container into `NavigationView.PageFactory` to construct pages.

### Inputs

```xml
<!-- Suggestions: update ItemsSource from TextChanged, run the search in QuerySubmitted -->
<tessel:AutoSuggestBox PlaceholderText="Search…" TextChanged="OnTextChanged" QuerySubmitted="OnQuery" />

<tessel:TimePicker SelectedTime="{Binding Alarm}" Is24Hour="True" MinuteIncrement="5" />
<tessel:ColorPicker Color="{Binding Accent}" IsAlphaEnabled="True" />
<tessel:RatingControl Value="{Binding Stars}" MaxRating="5" Caption="Your rating" />
<tessel:SegmentedControl SelectedIndex="1">
    <tessel:SegmentedItem Content="Day" />
    <tessel:SegmentedItem Content="Week" />
</tessel:SegmentedControl>
```

```csharp
void OnTextChanged(object? sender, AutoSuggestBoxTextChangedEventArgs e)
{
    if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        box.ItemsSource = Search(box.Text);
}
```

### Buttons

`DropDownButton`, `SplitButton` (main action + chevron) and `ToggleSplitButton` open the `ContextMenu` assigned to `DropDownMenu`:

```xml
<tessel:SplitButton Content="Send" Click="OnSend" tessel:ControlHelper.Icon="{tessel:Glyph Send}">
    <tessel:SplitButton.DropDownMenu>
        <ContextMenu>
            <MenuItem Header="Send later" />
            <MenuItem Header="Save as draft" />
        </ContextMenu>
    </tessel:SplitButton.DropDownMenu>
</tessel:SplitButton>

<tessel:Chip Content="WPF" IsRemovable="True" Removed="OnTagRemoved" />
<tessel:Chip Content="Unread" IsSelectable="True" />   <!-- filter chip: toggles IsChecked -->
```

### Navigation

```xml
<tessel:BreadcrumbBar ItemsSource="{Binding Path}" ItemClicked="OnCrumbClicked" />

<!-- Closable, draggable document tabs. Closing removes the tab unless the handler sets e.Cancel = true. -->
<tessel:TabView AddTabButtonClick="OnAddTab" TabCloseRequested="OnTabCloseRequested">
    <tessel:TabViewItem Header="Home" Icon="{tessel:Glyph Home}" IsClosable="False" />
</tessel:TabView>

<tessel:Pagination CurrentPage="{Binding Page}" PageCount="24" />

<!-- Events in chronological order. Layout="Alternate" alternates the sides; Orientation="Horizontal" lays it out sideways. -->
<tessel:Timeline>
    <tessel:TimelineItem Header="Order placed" Timestamp="10:02" Icon="{tessel:Glyph Shop}" Kind="Success">Payment received.</tessel:TimelineItem>
    <tessel:TimelineItem Header="Out for delivery" Timestamp="Tomorrow" IsPending="True" />
</tessel:Timeline>

<!-- From data: the item becomes the content; bind the other properties with an ItemContainerStyle. -->
<tessel:Timeline ItemsSource="{Binding Activity}">
    <tessel:Timeline.ItemContainerStyle>
        <Style TargetType="tessel:TimelineItem">
            <Setter Property="Header" Value="{Binding Title}" />
            <Setter Property="Timestamp" Value="{Binding Time}" />
            <Setter Property="TimestampStringFormat" Value="d MMM, HH:mm" />
            <Setter Property="Kind" Value="{Binding Kind}" />
        </Style>
    </tessel:Timeline.ItemContainerStyle>
</tessel:Timeline>

<tessel:Stepper CurrentStep="{Binding Step}">           <!-- Orientation="Vertical" for a timeline -->
    <tessel:StepperItem Header="Cart" Description="Review your items" />
    <tessel:StepperItem Header="Payment" IsError="True" />
</tessel:Stepper>
```

### Message and file dialogs

All dialogs open inside the window (like `ContentDialog`) and are awaited:

```csharp
// Message box
if (await MessageDialog.ShowAsync("Delete project?", "This can't be undone.",
        MessageDialogButtons.YesNo, MessageDialogIcon.Warning, destructive: true) == MessageDialogResult.Yes) { ... }

// Open
var open = new FileChooserDialog { Title = "Open images", Filter = "Images|*.png;*.jpg|All files|*.*", Multiselect = true };
if (await open.ShowAsync()) foreach (var path in open.FileNames) { ... }

var folder = new FileChooserDialog { Title = "Choose a folder", SelectFolders = true };
if (await folder.ShowAsync()) Use(folder.FileName);

// Save (asks before overwriting; adds the default extension)
var save = new FileSaverDialog { FileName = "report", DefaultExtension = ".pdf", Filter = "PDF|*.pdf|All files|*.*" };
if (await save.ShowAsync()) File.WriteAllBytes(save.FileName!, bytes);
```

Both dialogs have a search box (searches the open folder and its subfolders) and a Details / Thumbnails switch; set `ViewMode = FileBrowserView.Thumbnails` to start with image previews.

`FileBrowser` is the control behind them and can be used on its own: `<tessel:FileBrowser CurrentDirectory="C:\Projects" Multiselect="True" />`.

### Media: images, video and music

```xml
<tessel:ImageViewer Source="C:\Photos\holiday.jpg" />                     <!-- or add several to Images for a gallery -->
<tessel:VideoPlayer Source="C:\Videos\clip.mp4" AutoPlay="True" Title="Clip" />
<tessel:MusicPlayer x:Name="Player" />
```

```csharp
Viewer.Images.Add(@"C:\Photos\a.jpg");  Viewer.Images.Add(@"C:\Photos\b.jpg");   // thumbnails, arrows, slideshow
Player.AddFolder(@"C:\Music");  Player.IsShuffle = true;  Player.Repeat = RepeatMode.All;  Player.Play();
Player.TrackChanged += (_, _) => Title = Player.CurrentTrack?.DisplayName ?? "";
```

### Terminal

```xml
<tessel:Terminal x:Name="Shell" Prompt="PS> " CommandSubmitted="OnCommand" />
```

```csharp
void OnCommand(object? sender, TerminalCommandEventArgs e)
{
    if (e.Name == "hello") Shell.WriteSuccess($"Hello {e.Arguments}!");
    else Shell.WriteError($"'{e.Name}' is not a known command.");
}
```

### Code editor

```xml
<tessel:CodeEditor Syntax="csharp" Text="{Binding Source, Mode=TwoWay}" ShowMinimap="True" Rulers="100" ShowStatusBar="True" />
```

```csharp
editor.ToggleBreakpoint(12);                                          // red dot in the gutter, follows its line when the text is edited
editor.SetExecutionLine(12);                                          // debugger arrow and highlighted line
editor.AddDiagnostic(7, 9, 6, DiagnosticSeverity.Error, "CS0103: The name 'result' does not exist");   // squiggle, gutter icon, tooltip
editor.FoldAll();   editor.UnfoldAll();   editor.ShowFind(replace: true);   editor.GoToLine(120);
editor.CompletionProvider = new MyCompletionProvider();               // ICompletionProvider: your own suggestions
editor.LoadFile(path);   editor.SaveFile(path);                       // keeps the line endings, marks the changed lines as saved
```

The editor draws everything itself (no dependencies) and needs a monospaced font (the default is Cascadia Mono / Consolas).

### Macros in the code editor

```csharp
editor.StartMacroRecording();                       // or Ctrl+Shift+R: type, move, run commands, use the find panel
var macro = editor.StopMacroRecording()!;           // an EditorMacro: macro.Steps, macro.ToJson()
editor.PlayMacro(macro, repeat: 10);                // one undo step
editor.PlayMacro(macro, untilFailure: true);        // until a search finds nothing or the last line is reached

var comment = new EditorMacro("Comment and go down").Command("ToggleLineComment").Command("LineDown");
editor.Macros.Add(comment);
editor.PlayMacro("Comment and go down", untilFailure: true);
editor.CustomCommands["Shout"] = ed => { ed.InsertText("!"); return true; };   // usable in macros: ExecuteCommand("Shout")
```

### Chat

```xml
<tessel:ChatView x:Name="Chat" Title="Design team" Layout="Bubbles" Height="560" />
```

```csharp
var me = new ChatUser("You");
var alice = new ChatUser("Alice") { Presence = AvatarPresence.Online };
chat.CurrentUser = me;
chat.Users.Add(alice);                                   // @mentions
chat.Commands.Add(new ChatCommand("clear", "Clears the chat"));   // /commands

chat.AddMessage(new ChatMessage(alice, "Hi! Did you see the **new** layout?\n\n```csharp\nvar x = 42;\n```"));
chat.MessageSubmitted += (_, e) =>
{
    // The view adds the message itself; set e.Handled = true to do it yourself (e.Command, e.ReplyTo, e.Attachments are there).
    if (e.Command?.Name == "clear") { e.Handled = true; chat.Clear(); }
};

// An assistant: stream the answer.
var answer = new ChatMessage(bot, "") { IsStreaming = true };
chat.AddMessage(answer);
chat.IsGenerating = true;                                // the send button becomes a stop button (StopRequested)
answer.Append("Sure! Here is **a** function:\n\n```python\n");   // ...more chunks...
answer.IsStreaming = false;
chat.IsGenerating = false;

chat.SetTyping(alice, true);                             // "Alice is typing..."
chat.PrependMessages(olderMessages);                     // keeps what is on screen in place
chat.ReactionToggled += (_, e) => Save(e.Message, e.Emoji, e.Added);
```

### Floating panels

```xml
<tessel:FloatingPanelHost>
    <Grid x:Name="Viewport" />   <!-- fills the host, stays behind the panels -->
    <tessel:FloatingPanel Title="Inspector" Glyph="&#xE713;" X="24" Y="24" Width="270" Height="300" CanPin="True">...</tessel:FloatingPanel>
    <tessel:FloatingPanel Title="Console" X="150" Y="340" Width="520" Height="170" CanMaximize="True">...</tessel:FloatingPanel>
</tessel:FloatingPanelHost>
```

```csharp
host.Show(inspector);  host.Cascade();  host.Tile();
string layout = host.SaveLayout();   // later: host.RestoreLayout(layout)
```

### Node editor (visual scripting)

```xml
<tessel:NodeEditor x:Name="Editor" />
```

```csharp
var library = new NodeLibrary()
    .Add(new NodeTemplate("Event.BeginPlay", "Event Begin Play", "Events").FlowOut())
    .Add(new NodeTemplate("Math.Add", "Add", "Math").Input("A", "float", 0.0).Input("B", "float", 0.0).Output("Result", "float"))
    .Add(new NodeTemplate("Debug.Print", "Print String", "Debug").FlowIn().Input("Text", "any", "Hello").FlowOut());
Editor.Library = library;                                       // Space or a double click opens the search with these nodes

var graph = Editor.Graph!;                                      // the model: nodes, ports, connections, comments, undo
var begin = library.Find("Event.BeginPlay")!.CreateNode(0, 0);
var print = library.Find("Debug.Print")!.CreateNode(260, 0);
graph.AddNode(begin);
graph.AddNode(print);
graph.Connect(begin.Outputs[0], print.Inputs[0]);

foreach (var target in graph.FlowTargets(begin.Outputs[0])) { }  // your engine walks the graph: run target.Node by its TypeId
print.IsActive = true;                                           // glow on the node a running graph is at
string json = GraphSerializer.ToJson(graph);                     // and GraphSerializer.LoadInto(graph, json)

graph.InsertReroute(graph.Connections[0], new Point(130, 20));   // a dot that bends a wire (double click a wire in the editor)
var function = new NodeTemplate("Graph.Function", "Function", "Functions") { HasSubGraph = true }.FlowIn().FlowOut();
Editor.EnterSubGraph(function.CreateNode());                     // a graph inside a node: double click, breadcrumb, Alt+Left
var slider = new NodeTemplate("Ui.Slider", "Slider", "Inputs") { ContentFactory = n => new Slider { Width = 150 } }.Output("Value", "float");  // a control inside a node
```

### Virtual keyboard

```xml
<TextBox x:Name="Name" />
<tessel:VirtualKeyboard Layout="Qwertz" KeyHeight="48" />   <!-- types into the control that has the focus -->
<tessel:VirtualKeyboard Target="{Binding ElementName=Editor}" />   <!-- or into a fixed target -->
```

```csharp
keyboard.CustomLayout = new KeyboardLayout("Hex", [[KeyboardKey.Character("A"), KeyboardKey.Character("B"), KeyboardKey.Special(KeyAction.Backspace)]]);
keyboard.KeyPressed += (_, e) => { if (e.Text == "B") e.Handled = true; };   // handle a key yourself
```

### Charts and code highlighting

```xml
<tessel:Chart Kind="Bar" Title="Revenue" Categories="{Binding Quarters}" ValueFormat="N0">
    <tessel:ChartSeries Name="2025" Values="{Binding Revenue2025}" />
    <tessel:ChartSeries Name="Target" Kind="Line" Values="{Binding Targets}" />
</tessel:Chart>

<tessel:CodeBlock Syntax="csharp" Code="{Binding Snippet}" ShowLineNumbers="True" />   <!-- Syntax="auto" detects the language -->
<tessel:SmartTextBlock Text="{Binding Answer}" />                                      <!-- code in the text is found and highlighted -->
```

```csharp
var result = CodeDetector.Detect(text);                  // result.Language, result.Confidence, result.IsCode
IReadOnlyList<TextSegment> parts = CodeDetector.Split(message);   // prose and code (fenced or not) with the language of each
var tokens = CodeLanguages.Find("python")!.Tokenize(code);        // your own renderer
```

Highlighting covers C#, Java, JavaScript, TypeScript, Python, C, C++, Go, Rust, Kotlin, Swift, PHP, Ruby, SQL, HTML, XML/XAML, CSS, JSON, YAML, Bash and PowerShell.

### Dashboards, inputs and editor shell

```xml
<tessel:Gauge Value="72" Unit="%" Header="CPU">
    <tessel:GaugeRange From="80" To="100" Brush="{DynamicResource Tessel.DangerBrush}" />
</tessel:Gauge>
<tessel:Sparkline Values="{Binding Revenue}" Kind="Area" Height="40" />
<tessel:CalendarHeatmap Data="{Binding ActivityByDay}" DayClicked="OnDayClicked" />
<tessel:AvatarGroup ItemsSource="{Binding Team}" DisplayMemberPath="Name" PresenceMemberPath="Status" />
<tessel:TagInput Suggestions="{Binding AllLabels}" Tags="{Binding Labels}" />
<tessel:PropertyGrid SelectedObject="{Binding SelectedShape}" />
<tessel:GanttChart x:Name="Plan" TaskChanged="OnTaskChanged" />
<tessel:DockingManager Document="{Binding Editor}">
    <tessel:DockPane Title="Explorer" Side="Left">...</tessel:DockPane>
    <tessel:DockPane Title="Output" Side="Bottom">...</tessel:DockPane>
</tessel:DockingManager>
```

```csharp
CommandPalette.Attach(this, new[]                      // Ctrl+K
{
    new PaletteCommand("Save as...", SaveAs) { Category = "File", Shortcut = "Ctrl+Shift+S" },
    new PaletteCommand("Toggle theme", ToggleTheme) { Keywords = "dark light" },
});

var mention = new MentionBox { Candidates = new[] { "Ada Lovelace", "Alan Turing" } };   // type @ + letters
IReadOnlyList<string> who = mention.GetMentions();

Plan.Tasks.Add(new GanttTask("Design", start, end) { Progress = 0.5 });
Plan.Tasks.Add(new GanttTask("Build", end, end.AddDays(14)) { DependsOn = { design } });

string layout = Dock.SaveLayout();                       // remember the arrangement
Dock.RestoreLayout(layout);
```

### Curve editor

```xml
<tessel:CurveEditor x:Name="Curve" Height="300" CurrentTime="{Binding Time, Mode=TwoWay}" />
```

```csharp
Curve.Curve = AnimationCurve.FromEasing(CurveEasing.EaseOutBack);   // or build one with AddKey(time, value)
Curve.FitToCurve();

double progress = Curve.Curve.Evaluate(0.35);                        // use the curve anywhere, with or without the control
Curve.ApplyEasingToSelected(CurveEasing.EaseInOut);                   // shape the segment of the selected key
```

Drag keys and handles, drag a box (or Ctrl-click) to select several keys, double-click to add a key, Delete to remove the selected ones. Ctrl + mouse wheel zooms, a middle-button drag pans, Ctrl+Z / Ctrl+Y undo and redo (`Undo()`, `Redo()`, `CanUndo`).

### NotificationHost

```csharp
var toasts = NotificationHost.Attach(this);   // one host on top of the window (or put <tessel:NotificationHost /> last in your root grid)
toasts.Position = NotificationPosition.TopRight;

toasts.Show("Archived", "You can bring it back.", InfoBarSeverity.Success, actionText: "Undo", action: Restore);

var upload = toasts.Show("Uploading...", "0%", duration: Timeout.InfiniteTimeSpan);
upload.Message = "40%";                       // update it while it is visible
upload.Close();
```

### RangeSlider

```xml
<tessel:RangeSlider Minimum="0" Maximum="1000" LowerValue="200" UpperValue="650" MinimumRange="100" SnapInterval="50" />
```

Two thumbs select a range; `LowerValue` and `UpperValue` are two-way bindable and `RangeChanged` is raised when either changes.

### Animation timeline (video and pixel editors)

`AnimationTimeline` is an editing timeline: a ruler with a playhead, tracks with clips, markers, a loop region, zoom, snapping and playback. Positions are whole frames, so the same control works for a video editor (timecode, long clips) and a pixel editor (frame numbers, one-frame cels and keyframes).

```xml
<tessel:AnimationTimeline x:Name="Timeline" FramesPerSecond="24" Duration="480"
                          CurrentFrameChanged="OnFrameChanged" ClipsMoved="OnClipsMoved" />
```

```csharp
var video = new AnimationTrack("Video 1") { Height = 44 };
video.Clips.Add(new AnimationClip("Intro.mp4", start: 0, length: 120));
video.Clips.Add(new AnimationClip("Interview.mp4", start: 120, length: 180));
Timeline.Tracks.Add(video);
Timeline.Markers.Add(new AnimationMarker(120, "Interview"));

Timeline.Play();                                  // Space toggles playback
void OnFrameChanged(object s, RoutedPropertyChangedEventArgs<int> e) => Preview.ShowFrame(e.NewValue);

// A pixel editor: layers as tracks, one-frame cels, frame numbers on the ruler.
var pixels = new AnimationTimeline { FramesPerSecond = 12, Duration = 24, PixelsPerFrame = 34, TimeDisplay = TimelineTimeDisplay.Frames };
var layer = new AnimationTrack("Ball");
for (var frame = 0; frame < 24; frame++) layer.Clips.Add(new AnimationClip((frame + 1).ToString(), frame, 1));
layer.Clips.Add(new AnimationClip("", 6, 1) { IsKeyframe = true });   // a keyframe diamond
```

The user can scrub the ruler, drag a box to select several clips, drag clips (also to other tracks) and trim their edges, Shift-drag the ruler to set a loop region and zoom with Ctrl + mouse wheel. Everything they change is written to the model (`AnimationClip.Start`, `Length`, the track's `Clips`) and reported by `ClipsMoved`, `ClipsResized`, `ClipsDeleting`, `SelectionChanged` and `ClipActivated`.

Editing rules, undo and waveforms:

```csharp
Timeline.PreventOverlap = true;        // clips stop at their neighbors
Timeline.ConstrainToDuration = true;   // ...or AutoExtendDuration = true to grow the project instead

if (!Timeline.AddClip(video, new AnimationClip("Outro.mp4", 300, 90))) ShowMessage("No room there");

// Ctrl+Z / Ctrl+Y work out of the box; call these from your own Edit menu.
if (Timeline.CanUndo) Timeline.Undo();
Timeline.RecordHistory("Rename clip", undo: () => clip.Name = old, redo: () => clip.Name = renamed);

// Audio: peaks from raw samples; MediaLength lets the user trim into the recording without stretching the waveform.
var voice = new AnimationClip("Voice.wav", 0, 120) { MediaLength = 240, MediaStart = 30,
                                                      Waveform = AnimationWaveform.FromPcm16(samples, bins: 480) };
```

### Popups and loading states

```xml
<Button x:Name="Help" Content="Help" Click="OnHelp" />
<tessel:Flyout x:Name="HelpFlyout" Target="{Binding ElementName=Help}">…any content…</tessel:Flyout>
<tessel:TeachingTip x:Name="Tip" Target="{Binding ElementName=Help}" Title="New!" Subtitle="…" ActionButtonContent="Got it" />

<tessel:Skeleton Width="180" Height="16" />            <!-- shimmering placeholder; IsCircle="True" for avatars -->
<tessel:ProgressRing IsIndeterminate="False" Value="{Binding Percent}" />
```

`HelpFlyout.IsOpen = true;` (or `ShowAt(element)`) opens them. `ContentDialog` can show progress while a long operation runs:

```csharp
dialog.PrimaryButtonClick += async (_, e) =>
{
    e.Cancel = true;                       // keep the dialog open
    dialog.IsBusy = true;                  // progress bar + disabled primary/secondary buttons
    for (var i = 0; i <= 100; i += 10) { dialog.ReportProgress(i, $"Exporting… {i}%"); await Task.Delay(100); }
    dialog.Hide(ContentDialogResult.Primary);
};
```

Dialogs and snackbars work in any `Window` (they are placed on the window's adorner layer):

```csharp
var result = await new ContentDialog
{
    Title = "Delete file?",
    Content = "This can't be undone.",
    PrimaryButtonText = "Delete",
    CloseButtonText = "Cancel",
    IsPrimaryDestructive = true,
}.ShowAsync();

Snackbar.Show("Saved", "Your changes were saved.", InfoBarSeverity.Success);
```

## Icons

`Symbol` lists common Segoe Fluent Icons glyphs (with Segoe MDL2 Assets as a fallback on Windows 10). Use `{tessel:Glyph Name}` wherever a glyph string is expected, or `<tessel:FontIcon Symbol="Name" />`. The gallery's Icons page shows all of them.

## Building and publishing the NuGet package

```bash
dotnet pack src/Tessel.NET -c Release -o artifacts
```

This creates `artifacts/Tessel.NET.<version>.nupkg` (the library, its XML documentation, the README, the icon and the MIT license) and a `.snupkg` symbols package. The version comes from `<Version>` in `Directory.Build.props`. To publish to nuget.org, create an API key in your nuget.org account and run:

```bash
dotnet nuget push artifacts/Tessel.NET.<version>.nupkg --api-key <your key> --source https://api.nuget.org/v3/index.json
```

The symbols package is pushed together with it. Published versions cannot be changed, so bump the version (and add an entry to `CHANGELOG.md`) for every release.
