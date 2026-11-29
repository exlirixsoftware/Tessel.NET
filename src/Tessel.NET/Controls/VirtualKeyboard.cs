using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Tessel.NET.Controls;

/// <summary>What a key of the <see cref="VirtualKeyboard"/> does.</summary>
public enum KeyAction
{
    /// <summary>Types a character (or several).</summary>
    Character,
    Shift,
    CapsLock,
    AltGr,
    Space,
    Backspace,
    Delete,
    Enter,
    Tab,
    Escape,
    Left,
    Right,
    Up,
    Down,
    Home,
    End,
    /// <summary>Switches to the symbols page.</summary>
    Symbols,
    /// <summary>Switches back from the symbols page to the letters.</summary>
    Letters,
}

/// <summary>The built-in layouts of the <see cref="VirtualKeyboard"/>.</summary>
public enum KeyboardLayoutKind
{
    /// <summary>US English.</summary>
    Qwerty,
    /// <summary>German.</summary>
    Qwertz,
    /// <summary>French.</summary>
    Azerty,
    /// <summary>A number pad.</summary>
    Numeric,
}

/// <summary>One key: what it types in each state, how wide it is (1 is a normal key) and what it does.</summary>
public sealed class KeyboardKey
{
    private KeyboardKey(KeyAction action, string? normal, string? shift, string? altGr, string? label, double width)
    {
        Action = action;
        Normal = normal;
        Shift = shift;
        AltGr = altGr;
        Label = label;
        Width = width;
    }

    public KeyAction Action { get; }

    /// <summary>What the key types without Shift. For letters Shift gives the upper case automatically.</summary>
    public string? Normal { get; }

    /// <summary>What the key types with Shift; null uses the upper case of <see cref="Normal"/>.</summary>
    public string? Shift { get; }

    /// <summary>What the key types with AltGr; null means the key does nothing special with it.</summary>
    public string? AltGr { get; }

    /// <summary>The text on a special key; null uses a default ("Tab", an arrow).</summary>
    public string? Label { get; }

    /// <summary>The width relative to a normal key.</summary>
    public double Width { get; }

    /// <summary>A key that types text.</summary>
    public static KeyboardKey Character(string normal, string? shift = null, string? altGr = null, double width = 1) =>
        new(KeyAction.Character, normal, shift, altGr, null, width);

    /// <summary>A key that does something other than typing a character (Shift, Backspace, an arrow).</summary>
    public static KeyboardKey Special(KeyAction action, string? label = null, double width = 1) =>
        new(action, null, null, null, label, width);

    internal string TextFor(bool shift, bool capsLock, bool altGr)
    {
        var normal = Normal ?? string.Empty;
        if (altGr && AltGr != null) return AltGr;
        var isLetter = normal.Length == 1 && char.IsLetter(normal[0]);
        var upper = isLetter ? shift ^ capsLock : shift;
        return upper ? Shift ?? normal.ToUpperInvariant() : normal;
    }

    public override string ToString() => Action == KeyAction.Character ? Normal ?? string.Empty : Action.ToString();
}

/// <summary>The rows of keys of a keyboard. Make your own with <see cref="KeyboardKey.Character"/> and <see cref="KeyboardKey.Special"/>.</summary>
public sealed class KeyboardLayout
{
    public KeyboardLayout(string name, IEnumerable<IEnumerable<KeyboardKey>> rows)
    {
        Name = name;
        Rows = rows.Select(r => (IReadOnlyList<KeyboardKey>)r.ToList()).ToList();
    }

    public string Name { get; }

    public IReadOnlyList<IReadOnlyList<KeyboardKey>> Rows { get; }

    /// <summary>True when any key has an AltGr character (the keyboard shows an AltGr key then).</summary>
    public bool UsesAltGr => Rows.Any(r => r.Any(k => k.AltGr != null || k.Action == KeyAction.AltGr));

    private static KeyboardKey C(string normal, string? shift = null, string? altGr = null, double width = 1) => KeyboardKey.Character(normal, shift, altGr, width);

    private static KeyboardKey S(KeyAction action, string? label = null, double width = 1) => KeyboardKey.Special(action, label, width);

    private static IEnumerable<KeyboardKey> Letters(string letters) => letters.Select(c => C(c.ToString()));

    private static IEnumerable<KeyboardKey> Row(params object[] parts) => parts.SelectMany(p => p is KeyboardKey k ? new[] { k } : (IEnumerable<KeyboardKey>)p);

    private static IEnumerable<KeyboardKey> BottomRow(bool altGr) => Row(
        S(KeyAction.Symbols, "?123", 1.5),
        altGr ? S(KeyAction.AltGr, "AltGr", 1.5) : S(KeyAction.Escape, "Esc", 1.2),
        S(KeyAction.Left, null, 1.2),
        S(KeyAction.Space, null, altGr ? 7.8 : 8.1),
        S(KeyAction.Right, null, 1.2),
        S(KeyAction.Delete, "Del", 1.5));

    /// <summary>US English.</summary>
    public static KeyboardLayout Qwerty { get; } = new("QWERTY", [
        Row(C("`", "~"), C("1", "!"), C("2", "@"), C("3", "#"), C("4", "$"), C("5", "%"), C("6", "^"), C("7", "&"), C("8", "*"), C("9", "("), C("0", ")"), C("-", "_"), C("=", "+"), S(KeyAction.Backspace, null, 2)),
        Row(S(KeyAction.Tab, null, 1.5), Letters("qwertyuiop"), C("[", "{"), C("]", "}"), C("\\", "|", null, 1.5)),
        Row(S(KeyAction.CapsLock, "Caps", 1.8), Letters("asdfghjkl"), C(";", ":"), C("'", "\""), S(KeyAction.Enter, null, 2.2)),
        Row(S(KeyAction.Shift, null, 2.3), Letters("zxcvbnm"), C(",", "<"), C(".", ">"), C("/", "?"), S(KeyAction.Shift, null, 2.7)),
        BottomRow(false),
    ]);

    /// <summary>German.</summary>
    public static KeyboardLayout Qwertz { get; } = new("QWERTZ", [
        Row(C("^", "°"), C("1", "!"), C("2", "\"", "²"), C("3", "§", "³"), C("4", "$"), C("5", "%"), C("6", "&"), C("7", "/", "{"), C("8", "(", "["), C("9", ")", "]"), C("0", "=", "}"), C("ß", "?", "\\"), C("´", "`"), S(KeyAction.Backspace, null, 2)),
        Row(S(KeyAction.Tab, null, 1.5), C("q", null, "@"), C("w"), C("e", null, "€"), Letters("rtzuiop"), C("ü"), C("+", "*", "~"), S(KeyAction.Delete, "Del", 1.5)),
        Row(S(KeyAction.CapsLock, "Caps", 1.8), Letters("asdfghjkl"), C("ö"), C("ä"), S(KeyAction.Enter, null, 2.2)),
        Row(S(KeyAction.Shift, null, 1.5), C("<", ">", "|"), Letters("yxcvbn"), C("m", null, "µ"), C(",", ";"), C(".", ":"), C("-", "_"), S(KeyAction.Shift, null, 2.5)),
        BottomRow(true),
    ]);

    /// <summary>French.</summary>
    public static KeyboardLayout Azerty { get; } = new("AZERTY", [
        Row(C("²"), C("&", "1"), C("é", "2", "~"), C("\"", "3", "#"), C("'", "4", "{"), C("(", "5", "["), C("-", "6", "|"), C("è", "7", "`"), C("_", "8", "\\"), C("ç", "9", "^"), C("à", "0", "@"), C(")", "°", "]"), C("=", "+", "}"), S(KeyAction.Backspace, null, 2)),
        Row(S(KeyAction.Tab, null, 1.5), Letters("az"), C("e", null, "€"), Letters("rtyuiop"), C("^", "¨"), C("$", "£", "¤"), S(KeyAction.Delete, "Del", 1.5)),
        Row(S(KeyAction.CapsLock, "Caps", 1.8), Letters("qsdfghjklm"), C("ù", "%"), S(KeyAction.Enter, null, 2.2)),
        Row(S(KeyAction.Shift, null, 1.5), C("<", ">"), Letters("wxcvbn"), C(",", "?"), C(";", "."), C(":", "/"), C("!", "§"), S(KeyAction.Shift, null, 2.5)),
        BottomRow(true),
    ]);

    /// <summary>A number pad.</summary>
    public static KeyboardLayout Numeric { get; } = new("Numeric", [
        Row(C("7"), C("8"), C("9"), S(KeyAction.Backspace)),
        Row(C("4"), C("5"), C("6"), C("-")),
        Row(C("1"), C("2"), C("3"), C("+")),
        Row(C("0", null, null, 2), C(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator), S(KeyAction.Enter)),
    ]);

    /// <summary>Digits and symbols; the "?123" key of the letter layouts opens it.</summary>
    public static KeyboardLayout Symbols { get; } = new("Symbols", [
        Row(Letters("1234567890"), S(KeyAction.Backspace, null, 1.5)),
        Row(C("-"), C("/"), C(":"), C(";"), C("("), C(")"), C("$"), C("&"), C("@"), C("\""), S(KeyAction.Enter, null, 1.5)),
        Row(C("["), C("]"), C("{"), C("}"), C("#"), C("%"), C("^"), C("*"), C("+"), C("=")),
        Row(C("_"), C("\\"), C("|"), C("~"), C("<"), C(">"), C("€"), C("£"), C("¥"), C("•")),
        Row(S(KeyAction.Letters, "ABC", 1.5), S(KeyAction.Left), C(","), S(KeyAction.Space, null, 5), C("."), S(KeyAction.Right), S(KeyAction.Delete, "Del", 1.5)),
    ]);

    internal static KeyboardLayout Of(KeyboardLayoutKind kind) => kind switch
    {
        KeyboardLayoutKind.Qwertz => Qwertz,
        KeyboardLayoutKind.Azerty => Azerty,
        KeyboardLayoutKind.Numeric => Numeric,
        _ => Qwerty,
    };
}

/// <summary>A key press of the <see cref="VirtualKeyboard"/>.</summary>
public sealed class VirtualKeyEventArgs : EventArgs
{
    internal VirtualKeyEventArgs(KeyboardKey key, string? text)
    {
        Key = key;
        Text = text;
    }

    public KeyboardKey Key { get; }

    public KeyAction Action => Key.Action;

    /// <summary>The text that is typed (null for keys that type none).</summary>
    public string? Text { get; }

    /// <summary>Set to true to stop the keyboard from sending the key to the focused control.</summary>
    public bool Handled { get; set; }
}

/// <summary>
/// An on-screen keyboard. Its keys never take the keyboard focus, so a click or a touch on a key types into the control that has the focus
/// (a <see cref="System.Windows.Controls.TextBox"/>, a <see cref="CodeEditor"/>, anything that takes text input) or into <see cref="Target"/>.
/// Shift works for one key (twice in a row switches Caps Lock on), Caps Lock, AltGr and the symbols page are keys too, and a held key repeats.
/// <code>&lt;tessel:VirtualKeyboard Layout="Qwertz" KeyHeight="48" /&gt;</code>
/// </summary>
[TemplatePart(Name = "PART_Rows", Type = typeof(Panel))]
public class VirtualKeyboard : Control
{
    private sealed record KeyButton(KeyboardKey Key, ButtonBase Button);

    private readonly List<KeyButton> _buttons = [];
    private Panel? _rows;
    private bool _shift;
    private bool _capsLock;
    private bool _altGr;
    private bool _symbols;
    private DateTime _lastShiftTap = DateTime.MinValue;

    static VirtualKeyboard()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(VirtualKeyboard), new FrameworkPropertyMetadata(typeof(VirtualKeyboard)));
        FocusableProperty.OverrideMetadata(typeof(VirtualKeyboard), new FrameworkPropertyMetadata(false));
    }

    public static readonly DependencyProperty LayoutProperty = DependencyProperty.Register(
        nameof(Layout), typeof(KeyboardLayoutKind), typeof(VirtualKeyboard), new PropertyMetadata(KeyboardLayoutKind.Qwerty, (d, _) => ((VirtualKeyboard)d).OnLayoutChanged()));

    public static readonly DependencyProperty CustomLayoutProperty = DependencyProperty.Register(
        nameof(CustomLayout), typeof(KeyboardLayout), typeof(VirtualKeyboard), new PropertyMetadata(null, (d, _) => ((VirtualKeyboard)d).OnLayoutChanged()));

    public static readonly DependencyProperty KeyHeightProperty = DependencyProperty.Register(
        nameof(KeyHeight), typeof(double), typeof(VirtualKeyboard), new PropertyMetadata(46.0, (d, _) => ((VirtualKeyboard)d).Rebuild()), v => (double)v >= 16);

    public static readonly DependencyProperty KeySpacingProperty = DependencyProperty.Register(
        nameof(KeySpacing), typeof(double), typeof(VirtualKeyboard), new PropertyMetadata(3.0, (d, _) => ((VirtualKeyboard)d).Rebuild()), v => (double)v >= 0);

    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(UIElement), typeof(VirtualKeyboard), new PropertyMetadata(null));

    public static readonly DependencyProperty SendToFocusedElementProperty = DependencyProperty.Register(
        nameof(SendToFocusedElement), typeof(bool), typeof(VirtualKeyboard), new PropertyMetadata(true));

    private static readonly DependencyPropertyKey IsShiftActivePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsShiftActive), typeof(bool), typeof(VirtualKeyboard), new PropertyMetadata(false));

    public static readonly DependencyProperty IsShiftActiveProperty = IsShiftActivePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsCapsLockActivePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsCapsLockActive), typeof(bool), typeof(VirtualKeyboard), new PropertyMetadata(false));

    public static readonly DependencyProperty IsCapsLockActiveProperty = IsCapsLockActivePropertyKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsAltGrActivePropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsAltGrActive), typeof(bool), typeof(VirtualKeyboard), new PropertyMetadata(false));

    public static readonly DependencyProperty IsAltGrActiveProperty = IsAltGrActivePropertyKey.DependencyProperty;

    /// <summary>A built-in layout; <see cref="CustomLayout"/> takes precedence when it is set.</summary>
    public KeyboardLayoutKind Layout
    {
        get => (KeyboardLayoutKind)GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    /// <summary>A layout of your own; null uses <see cref="Layout"/>.</summary>
    public KeyboardLayout? CustomLayout
    {
        get => (KeyboardLayout?)GetValue(CustomLayoutProperty);
        set => SetValue(CustomLayoutProperty, value);
    }

    /// <summary>The height of a row of keys.</summary>
    public double KeyHeight
    {
        get => (double)GetValue(KeyHeightProperty);
        set => SetValue(KeyHeightProperty, value);
    }

    /// <summary>The space between keys.</summary>
    public double KeySpacing
    {
        get => (double)GetValue(KeySpacingProperty);
        set => SetValue(KeySpacingProperty, value);
    }

    /// <summary>The control the keys type into; null uses the control that has the keyboard focus.</summary>
    public UIElement? Target
    {
        get => (UIElement?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    /// <summary>When false the keyboard only raises <see cref="KeyPressed"/> and sends nothing itself.</summary>
    public bool SendToFocusedElement
    {
        get => (bool)GetValue(SendToFocusedElementProperty);
        set => SetValue(SendToFocusedElementProperty, value);
    }

    /// <summary>Shift is on for the next key.</summary>
    public bool IsShiftActive => (bool)GetValue(IsShiftActiveProperty);

    public bool IsCapsLockActive => (bool)GetValue(IsCapsLockActiveProperty);

    /// <summary>AltGr is on for the next key.</summary>
    public bool IsAltGrActive => (bool)GetValue(IsAltGrActiveProperty);

    /// <summary>The layout that is shown now: the symbols page when it is open, otherwise the custom or the built-in layout.</summary>
    public KeyboardLayout ActiveLayout => _symbols ? KeyboardLayout.Symbols : CustomLayout ?? KeyboardLayout.Of(Layout);

    /// <summary>Raised for every key before it is sent. Set <see cref="VirtualKeyEventArgs.Handled"/> to send it yourself.</summary>
    public event EventHandler<VirtualKeyEventArgs>? KeyPressed;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _rows = GetTemplateChild("PART_Rows") as Panel;
        Rebuild();
    }

    private void OnLayoutChanged()
    {
        _symbols = false;
        Rebuild();
    }

    // ---------------------------------------------------------------------------------------------------------------- building

    private void Rebuild()
    {
        if (_rows == null) return;
        _rows.Children.Clear();
        _buttons.Clear();
        var layout = ActiveLayout;
        var style = _rows.TryFindResource("Tessel.VirtualKeyboard.Key") as Style;
        var spacing = KeySpacing;
        foreach (var row in layout.Rows)
        {
            var grid = new Grid { Height = KeyHeight + spacing };
            var column = 0;
            foreach (var key in row)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(key.Width, GridUnitType.Star) });
                var button = new RepeatButton
                {
                    Focusable = false,
                    Delay = 450,
                    Interval = 55,
                    Margin = new Thickness(spacing / 2),
                    ClickMode = ClickMode.Press,
                    FontFamily = FontFamily,
                    FontSize = FontSize,
                };
                if (style != null) button.Style = style;
                Grid.SetColumn(button, column++);
                var captured = key;
                button.Click += (_, _) => Press(captured);
                grid.Children.Add(button);
                _buttons.Add(new KeyButton(key, button));
            }
            _rows.Children.Add(grid);
        }
        RefreshKeys();
    }

    private static string DefaultLabel(KeyAction action) => action switch
    {
        KeyAction.Shift => "⇧",
        KeyAction.Backspace => "⌫",
        KeyAction.Enter => "⏎",
        KeyAction.Tab => "Tab",
        KeyAction.Left => "←",
        KeyAction.Right => "→",
        KeyAction.Up => "↑",
        KeyAction.Down => "↓",
        KeyAction.Home => "Home",
        KeyAction.End => "End",
        KeyAction.Escape => "Esc",
        KeyAction.Delete => "Del",
        KeyAction.CapsLock => "Caps",
        KeyAction.AltGr => "AltGr",
        KeyAction.Symbols => "?123",
        KeyAction.Letters => "ABC",
        _ => string.Empty,
    };

    /// <summary>Updates the labels and the look of the modifier keys after Shift, Caps Lock, AltGr or the page changed.</summary>
    private void RefreshKeys()
    {
        SetValue(IsShiftActivePropertyKey, _shift);
        SetValue(IsCapsLockActivePropertyKey, _capsLock);
        SetValue(IsAltGrActivePropertyKey, _altGr);
        foreach (var (key, button) in _buttons.Select(b => (b.Key, b.Button)))
        {
            if (key.Action == KeyAction.Character)
            {
                button.Content = key.TextFor(_shift, _capsLock, _altGr);
                button.Tag = "Key";
                continue;
            }
            button.Content = key.Label ?? DefaultLabel(key.Action);
            button.Tag = key.Action switch
            {
                KeyAction.Shift when _shift || _capsLock => "Active",
                KeyAction.CapsLock when _capsLock => "Active",
                KeyAction.AltGr when _altGr => "Active",
                KeyAction.Enter => "Accent",
                KeyAction.Space => "Key",
                _ => "Special",
            };
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- pressing

    /// <summary>Presses a key as if it was clicked.</summary>
    public void Press(KeyboardKey key)
    {
        string? text = null;
        switch (key.Action)
        {
            case KeyAction.Shift:
                if (_capsLock)
                {
                    _capsLock = false;
                    _shift = false;
                }
                else if (_shift && DateTime.UtcNow - _lastShiftTap < TimeSpan.FromMilliseconds(500))
                {
                    _capsLock = true;
                    _shift = false;
                }
                else
                {
                    _shift = !_shift;
                }
                _lastShiftTap = DateTime.UtcNow;
                RefreshKeys();
                return;
            case KeyAction.CapsLock:
                _capsLock = !_capsLock;
                _shift = false;
                RefreshKeys();
                return;
            case KeyAction.AltGr:
                _altGr = !_altGr;
                RefreshKeys();
                return;
            case KeyAction.Symbols:
                _symbols = true;
                Rebuild();
                return;
            case KeyAction.Letters:
                _symbols = false;
                Rebuild();
                return;
            case KeyAction.Character:
                text = key.TextFor(_shift, _capsLock, _altGr);
                break;
            case KeyAction.Space:
                text = " ";
                break;
        }

        var args = new VirtualKeyEventArgs(key, text);
        KeyPressed?.Invoke(this, args);
        if (!args.Handled && SendToFocusedElement) Send(key.Action, text);
        KeepFocus();

        if (key.Action == KeyAction.Character && (_shift || _altGr))
        {
            _shift = false;
            _altGr = false;
            RefreshKeys();
        }
    }

    /// <summary>A click can move the focus to a focusable parent of the keyboard; put it back on the control that had it.</summary>
    private void KeepFocus()
    {
        if (Keyboard.FocusedElement is not UIElement previous || IsInsideKeyboard(previous)) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!ReferenceEquals(Keyboard.FocusedElement, previous) && previous.IsVisible && previous.IsEnabled) previous.Focus();
        }));
    }

    // ---------------------------------------------------------------------------------------------------------------- sending

    private UIElement? FindTarget()
    {
        var target = Target;
        if (target != null) return FocusableInside(target);
        return Keyboard.FocusedElement is UIElement focused && !IsInsideKeyboard(focused) ? focused : null;
    }

    /// <summary>The element itself when it can take the focus, otherwise its first focusable child (a <see cref="CodeEditor"/> is not focusable, its text view is).</summary>
    private static UIElement FocusableInside(UIElement element)
    {
        if (element.Focusable) return element;
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(element);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(current); i++)
            {
                var child = VisualTreeHelper.GetChild(current, i);
                if (child is UIElement { Focusable: true, IsVisible: true } focusable) return focusable;
                queue.Enqueue(child);
            }
        }
        return element;
    }

    private bool IsInsideKeyboard(DependencyObject element)
    {
        for (var current = element; current != null; current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, this)) return true;
        }
        return false;
    }

    private static Key? WpfKey(KeyAction action) => action switch
    {
        KeyAction.Backspace => Key.Back,
        KeyAction.Delete => Key.Delete,
        KeyAction.Enter => Key.Enter,
        KeyAction.Tab => Key.Tab,
        KeyAction.Escape => Key.Escape,
        KeyAction.Left => Key.Left,
        KeyAction.Right => Key.Right,
        KeyAction.Up => Key.Up,
        KeyAction.Down => Key.Down,
        KeyAction.Home => Key.Home,
        KeyAction.End => Key.End,
        _ => null,
    };

    private void Send(KeyAction action, string? text)
    {
        var target = FindTarget();
        if (target == null) return;
        if (text != null)
        {
            SendText(target, text);
            return;
        }
        if (WpfKey(action) is { } key) SendKey(target, key);
    }

    /// <summary>Types text into an element the way the keyboard does (preview and bubbling text input events).</summary>
    public static void SendText(UIElement target, string text)
    {
        var composition = new TextComposition(InputManager.Current, target, text);
        var preview = new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = UIElement.PreviewTextInputEvent };
        target.RaiseEvent(preview);
        if (preview.Handled) return;
        target.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = UIElement.TextInputEvent });
    }

    /// <summary>Presses and releases a key on an element (key down and up, preview and bubbling).</summary>
    public static void SendKey(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target);
        if (source == null) return;
        var time = Environment.TickCount;
        KeyEventArgs Make(RoutedEvent routed) => new(Keyboard.PrimaryDevice, source, time, key) { RoutedEvent = routed };

        var down = Make(Keyboard.PreviewKeyDownEvent);
        target.RaiseEvent(down);
        if (!down.Handled) target.RaiseEvent(Make(Keyboard.KeyDownEvent));
        var up = Make(Keyboard.PreviewKeyUpEvent);
        target.RaiseEvent(up);
        if (!up.Handled) target.RaiseEvent(Make(Keyboard.KeyUpEvent));
    }
}
