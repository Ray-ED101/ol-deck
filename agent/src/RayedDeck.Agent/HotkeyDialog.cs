using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RayedDeck.Core;

namespace RayedDeck.Agent;

/// <summary>
/// Making or changing one custom command, at the PC and only at the PC:
/// a name, the modifiers to hold, one key from the bounded list and a
/// drawn icon. There is nowhere here to type a program, a path, an
/// argument or a second chord, because a command is one shortcut and
/// nothing else.
///
/// The chord is shown as it is built, a chord Windows would ignore says
/// so and cannot be saved, and a chord with teeth — Alt+F4, Shift+Delete
/// — says what it will do and can still be saved, because the person
/// choosing is at their own machine.
///
/// The dialog sizes itself to its content in device-independent units,
/// clamped to the work area, with Cancel and Save docked below a
/// scrolling body: on a short or scaled display the body scrolls and the
/// buttons stay on screen, never below the dialog's own edge.
/// </summary>
internal sealed class HotkeyDialog : Window
{
    private sealed record Choice(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    internal sealed record Result(
        string Label, HotkeyModifiers Modifiers, string KeyId, string Icon);

    private readonly TextBox _label;
    private readonly Dictionary<HotkeyModifiers, Button> _modifiers = [];
    private readonly ComboBox _key;
    private readonly ComboBox _icon;
    private readonly TextBlock _preview;
    private readonly TextBlock _note;
    private readonly Button _save;
    private HotkeyModifiers _held;

    private HotkeyDialog(CustomCommand? existing)
    {
        Title = existing is null ? "New hotkey" : "Edit hotkey";
        WpfUi.Apply(this);
        var work = SystemParameters.WorkArea;
        Width = Math.Min(480, Math.Max(280, work.Width - 24));
        MaxHeight = Math.Max(300, work.Height - 24);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _held = existing?.Modifiers ?? HotkeyModifiers.Ctrl | HotkeyModifiers.Shift;
        _label = WpfUi.TextBox(existing?.Label ?? string.Empty, CommandRules.MaxLabelLength);
        _label.Padding = new Thickness(12, 9, 12, 9);
        AutomationProperties.SetName(_label, "Name");
        _label.TextChanged += (_, _) => RefreshChord();
        _preview = WpfUi.Text(string.Empty, 21, true);
        _preview.Margin = new Thickness(0, 20, 0, 0);
        _note = WpfUi.Text(string.Empty, 14, false, WpfUi.MutedBrush);
        _note.Margin = new Thickness(0, 8, 0, 4);
        _save = WpfUi.Button(existing is null ? "Add command" : "Save command", true);
        _key = Picker("Key", CommandRules.Keys.Select(k => new Choice(k.Id, k.Label)),
            existing?.KeyId ?? "P");
        _key.SelectionChanged += (_, _) => RefreshChord();
        _icon = Picker("Icon",
            PanelLayoutRules.IconNames.Select(n => new Choice(n, EditorUi.Pretty(n))),
            existing?.Icon ?? "KEYBOARD");

        var body = new StackPanel { Margin = new Thickness(24, 22, 24, 8) };
        var heading = WpfUi.Text(Title, 20, true);
        heading.Margin = new Thickness(0, 0, 0, 10);
        body.Children.Add(heading);
        body.Children.Add(WpfUi.Text(
            "One shortcut, sent to the program in front when its tile is tapped. "
            + "Commands are made here; the phone can only tap the ones on this PC.",
            14, false, WpfUi.MutedBrush));
        body.Children.Add(Caption("NAME"));
        body.Children.Add(EditorUi.WithPlaceholder(
            _label, "OBS scene, Mute Discord…", multiline: false));
        body.Children.Add(Caption("HOLD"));
        body.Children.Add(ModifierRow());
        body.Children.Add(Caption("KEY"));
        body.Children.Add(_key);
        body.Children.Add(Caption("ICON"));
        body.Children.Add(_icon);
        body.Children.Add(_preview);
        body.Children.Add(_note);

        _save.IsDefault = true;
        _save.Click += (_, _) =>
        {
            if (Problem() is not null)
            {
                RefreshChord();
                return;
            }

            DialogResult = true;
            Close();
        };
        var cancel = WpfUi.Button("Cancel");
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Close();
        var actions = new Grid { Margin = new Thickness(24, 12, 24, 22) };
        actions.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition
        { Width = new GridLength(1, GridUnitType.Star) });
        cancel.Margin = new Thickness(0, 0, 6, 0);
        _save.Margin = new Thickness(6, 0, 0, 0);
        Grid.SetColumn(cancel, 0);
        Grid.SetColumn(_save, 1);
        actions.Children.Add(cancel);
        actions.Children.Add(_save);

        // The actions are docked, not stacked after the body, so a work
        // area too short for the whole dialog scrolls the body instead
        // of losing the buttons.
        var root = new DockPanel();
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);
        root.Children.Add(WpfUi.Scroll(body));
        Content = root;
        Loaded += (_, _) =>
        {
            _label.Focus();
            _label.SelectAll();
        };
        RefreshChord();
    }

    /// <summary>The command as chosen, or null when cancelled. Saving it
    /// is the store's, which checks the same rules again.</summary>
    public static Result? Ask(Window owner, CustomCommand? existing = null)
    {
        var dialog = new HotkeyDialog(existing);
        if (owner.IsVisible)
        {
            dialog.Owner = owner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return dialog.ShowDialog() == true
            ? new Result(
                dialog._label.Text, dialog._held,
                ((Choice)dialog._key.SelectedItem!).Value,
                ((Choice)dialog._icon.SelectedItem!).Value)
            : null;
    }

    private UIElement ModifierRow()
    {
        var row = new UniformGrid { Columns = 4, Rows = 1 };
        var names = new[]
        {
            (HotkeyModifiers.Win, "Win"), (HotkeyModifiers.Ctrl, "Ctrl"),
            (HotkeyModifiers.Alt, "Alt"), (HotkeyModifiers.Shift, "Shift"),
        };
        for (var i = 0; i < names.Length; i++)
        {
            var (modifier, text) = names[i];
            var button = EditorUi.Toggle(text);
            button.Margin = new Thickness(i == 0 ? 0 : 5, 0, i == 3 ? 0 : 5, 0);
            button.Click += (_, _) =>
            {
                _held = _held.HasFlag(modifier) ? _held & ~modifier : _held | modifier;
                RefreshChord();
            };
            _modifiers[modifier] = button;
            row.Children.Add(button);
        }

        return row;
    }

    private static ComboBox Picker(string name, IEnumerable<Choice> choices, string current)
    {
        var combo = WpfUi.Combo();
        AutomationProperties.SetName(combo, name);
        var items = choices.ToList();
        combo.ItemsSource = items;
        combo.SelectedIndex = Math.Max(0, items.FindIndex(c => c.Value == current));
        combo.ToolTip = (combo.SelectedItem as Choice)?.Label;
        combo.SelectionChanged += (_, _) =>
            combo.ToolTip = (combo.SelectedItem as Choice)?.Label;
        return combo;
    }

    private static TextBlock Caption(string text)
    {
        var caption = WpfUi.Text(text, 13, true, WpfUi.FaintBrush);
        caption.Margin = new Thickness(0, 18, 0, 8);
        return caption;
    }

    private string? Problem() =>
        CommandRules.CleanLabel(_label.Text) is null
            ? "Give the command a name the phone can show."
            : CommandRules.Problem(_held, ((Choice?)_key.SelectedItem)?.Value);

    private void RefreshChord()
    {
        foreach (var (modifier, button) in _modifiers)
        {
            EditorUi.PaintToggle(button, _held.HasFlag(modifier), filled: true);
        }

        var keyId = ((Choice?)_key.SelectedItem)?.Value;
        _preview.Text = keyId is null ? string.Empty : CommandRules.Detail(_held, keyId);
        var problem = Problem();
        var warning = problem is null ? CommandRules.Warning(_held, keyId) : null;
        _note.Text = problem ?? warning
            ?? "The tile reports that the shortcut was sent; what the program "
                + "in front does with it is that program's.";
        _note.Foreground = problem is not null || warning is not null
            ? WpfUi.AmberBrush
            : WpfUi.MutedBrush;
        _save.IsEnabled = problem is null;
    }
}
