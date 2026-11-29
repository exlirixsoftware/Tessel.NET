using System.Windows;
using System.Windows.Controls;
using Tessel.NET.Controls;

namespace Tessel.Gallery.Pages;

public partial class KeyboardPage : UserControl
{
    private static readonly string[] LayoutNames = ["QWERTY (US)", "QWERTZ (German)", "AZERTY (French)", "Number pad"];

    private bool _ready;

    public KeyboardPage()
    {
        InitializeComponent();
        foreach (var name in LayoutNames) LayoutPicker.Items.Add(name);
        LayoutPicker.SelectedIndex = 0;
        Keyboard.KeyPressed += (_, e) => Log.Text = $"Last key: {e.Action}" + (e.Text is { Length: > 0 } text ? $" \"{text}\"" : string.Empty);
        Editor.Text = "// Click the editor, then use the keyboard below.\nvar total = 0;\n";

        HexKeyboard.CustomLayout = new KeyboardLayout("Hex", [
            [Digit("7"), Digit("8"), Digit("9"), Letter("A"), Letter("B")],
            [Digit("4"), Digit("5"), Digit("6"), Letter("C"), Letter("D")],
            [Digit("1"), Digit("2"), Digit("3"), Letter("E"), Letter("F")],
            [KeyboardKey.Character("0", null, null, 1), KeyboardKey.Character("x"), KeyboardKey.Character("Q"), KeyboardKey.Special(KeyAction.Backspace, null, 1), KeyboardKey.Special(KeyAction.Enter, null, 1)],
        ]);
        HexKeyboard.KeyPressed += (_, e) =>
        {
            if (e.Text == "Q") e.Handled = true;
        };
        _ready = true;
        OnHeightChanged(this, null!);
    }

    private static KeyboardKey Digit(string text) => KeyboardKey.Character(text);

    private static KeyboardKey Letter(string text) => KeyboardKey.Character(text);

    private void OnLayoutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready && LayoutPicker.SelectedIndex < 0) return;
        Keyboard.Layout = LayoutPicker.SelectedIndex switch
        {
            1 => KeyboardLayoutKind.Qwertz,
            2 => KeyboardLayoutKind.Azerty,
            3 => KeyboardLayoutKind.Numeric,
            _ => KeyboardLayoutKind.Qwerty,
        };
    }

    private void OnHeightChanged(object sender, RoutedPropertyChangedEventArgs<double>? e)
    {
        if (!_ready) return;
        Keyboard.KeyHeight = HeightSlider.Value;
        HeightText.Text = $"Key height {HeightSlider.Value:0}";
    }
}
