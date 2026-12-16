using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using RayedDeck.Core;
using Windows.System;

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
/// The dialog is sized for its content in device-independent units,
/// clamped to the work area, with Cancel and Save in a row of their
/// own below a scrolling body: on a short or scaled display the body
/// scrolls and the buttons stay on screen, never below the dialog's
/// own edge. WinUI has no size-to-content window, so the height is the
/// content's at the shared type sizes and the scrolling body is what
/// forgives a display, or a font, that disagrees.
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
    // The bounded lists behind the two pickers, which hold the labels
    // alone: a WinUI combo given objects of a private type has no
    // promise to show their words rather than their type's name.
    private readonly IReadOnlyList<Choice> _keys;
    private readonly IReadOnlyList<Choice> _icons;
    private HotkeyModifiers _held;
    private bool _result;
    private TaskCompletionSource<bool>? _modal;

    private HotkeyDialog(CustomCommand? existing)
    {
        Title = existing is null ? "New hotkey" : "Edit hotkey";
        DeckUi.Apply(this);
        DeckUi.FitToWorkArea(this, width: 480, height: 700, minWidth: 360, minHeight: 360);
        // One small question, not a window to arrange: no resizing,
        // no maximising, and no place of its own in the taskbar.
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        _held = existing?.Modifiers ?? HotkeyModifiers.Ctrl | HotkeyModifiers.Shift;
        _label = DeckUi.TextBox(existing?.Label ?? string.Empty, CommandRules.MaxLabelLength);
        _label.Padding = new Thickness(12, 9, 12, 9);
        AutomationProperties.SetName(_label, "Name");
        _label.TextChanged += (_, _) => RefreshChord();
        _preview = DeckUi.Text(string.Empty, 21, true);
        _preview.Margin = new Thickness(0, 20, 0, 0);
        _note = DeckUi.Text(string.Empty, 14, false, DeckUi.MutedBrush);
        _note.Margin = new Thickness(0, 8, 0, 4);
        _save = DeckUi.Button(existing is null ? "Add command" : "Save command", true);
        _keys = CommandRules.Keys.Select(k => new Choice(k.Id, k.Label)).ToList();
        _key = Picker("Key", _keys, existing?.KeyId ?? "P");
        _key.SelectionChanged += (_, _) => RefreshChord();
        _icons = PanelLayoutRules.IconNames
            .Select(n => new Choice(n, EditorUi.Pretty(n))).ToList();
        _icon = Picker("Icon", _icons, existing?.Icon ?? "KEYBOARD");

        var body = new StackPanel { Margin = new Thickness(24, 22, 24, 8) };
        var heading = DeckUi.Text(Title, 20, true);
        heading.Margin = new Thickness(0, 0, 0, 10);
        body.Children.Add(heading);
        body.Children.Add(DeckUi.Text(
            "One shortcut, sent to the program in front when its tile is tapped. "
            + "Commands are made here; the phone can only tap the ones on this PC.",
            14, false, DeckUi.MutedBrush));
        body.Children.Add(Caption("NAME"));
        _label.PlaceholderText = "OBS scene, Mute Discord…";
        body.Children.Add(_label);
        body.Children.Add(Caption("HOLD"));
        body.Children.Add(ModifierRow());
        body.Children.Add(Caption("KEY"));
        body.Children.Add(_key);
        body.Children.Add(Caption("ICON"));
        body.Children.Add(_icon);
        body.Children.Add(_preview);
        body.Children.Add(_note);

        _save.Click += (_, _) => Save();
        var cancel = DeckUi.Button("Cancel");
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

        // The actions have a row of their own, not a place after the
        // body, so a work area too short for the whole dialog scrolls
        // the body instead of losing the buttons.
        var root = new Grid { Background = DeckUi.BackgroundBrush };
        root.RowDefinitions.Add(new RowDefinition
        { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scroll = DeckUi.Scroll(body);
        Grid.SetRow(scroll, 0);
        Grid.SetRow(actions, 1);
        root.Children.Add(scroll);
        root.Children.Add(actions);
        Content = root;
        // Enter and Escape, which a WinUI button cannot be told to
        // own: Escape cancels and Enter saves, except while a picker
        // is open — there both keys are the picker's — and except
        // Enter on a button or a picker, which is that control's own
        // press, never a save from under it.
        root.PreviewKeyDown += (_, e) =>
        {
            if (_key.IsDropDownOpen || _icon.IsDropDownOpen)
            {
                return;
            }

            if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                Close();
            }
            else if (e.Key == VirtualKey.Enter
                && !(root.XamlRoot is { } xamlRoot
                    && FocusManager.GetFocusedElement(xamlRoot) is Button or ComboBox))
            {
                e.Handled = true;
                Save();
            }
        };
        root.Loaded += (_, _) =>
        {
            _ = _label.Focus(FocusState.Programmatic);
            _label.SelectAll();
        };
        RefreshChord();
    }

    private void Save()
    {
        if (Problem() is not null)
        {
            RefreshChord();
            return;
        }

        _result = true;
        Close();
    }

    /// <summary>The command as chosen, or null when cancelled. Saving it
    /// is the store's, which checks the same rules again.</summary>
    public static async Task<Result?> AskAsync(
        Window owner, CustomCommand? existing = null)
    {
        var dialog = new HotkeyDialog(existing);
        return await dialog.ShowModalAsync(owner)
            ? new Result(
                dialog._label.Text, dialog._held,
                Chosen(dialog._key, dialog._keys)!,
                Chosen(dialog._icon, dialog._icons)!)
            : null;
    }

    /// <summary>
    /// This dialog in front of its owner until it closes: true only
    /// on a save the rules allow, false on Cancel, Escape and the X.
    /// WinUI has no modal window of its own, so the owner's content
    /// stops taking pointer and keyboard while this is open and takes them
    /// again, with the focus, when this closes.
    /// </summary>
    public Task<bool> ShowModalAsync(Window owner)
    {
        if (_modal is not null)
        {
            return _modal.Task;
        }

        _modal = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var restoreOwner = DeckUi.BlockForModal(owner);

        Closed += (_, _) =>
        {
            restoreOwner();

            try
            {
                owner.Activate();
            }
            catch (Exception ex) when (ex is InvalidOperationException
                                           or System.Runtime.InteropServices.COMException)
            {
                // The owner went first — the agent quitting takes
                // both windows — and there is nothing to hand the
                // focus back to.
            }

            _modal.TrySetResult(_result);
        };
        try
        {
            Activate();
        }
        catch
        {
            // Never leave the owner disabled under a dialog that
            // could not open.
            restoreOwner();
            throw;
        }

        return _modal.Task;
    }

    private UIElement ModifierRow()
    {
        // Four equal columns, which is all WPF's UniformGrid was
        // doing here; WinUI has no such panel.
        var row = new Grid();
        for (var column = 0; column < 4; column++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition
            { Width = new GridLength(1, GridUnitType.Star) });
        }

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
            Grid.SetColumn(button, i);
            row.Children.Add(button);
        }

        return row;
    }

    private static ComboBox Picker(
        string name, IReadOnlyList<Choice> choices, string current)
    {
        var combo = DeckUi.Combo();
        AutomationProperties.SetName(combo, name);
        combo.HorizontalAlignment = HorizontalAlignment.Stretch;
        combo.ItemsSource = choices.Select(choice => choice.Label).ToList();
        var index = choices.ToList().FindIndex(c => c.Value == current);
        combo.SelectedIndex = Math.Max(0, index);
        void Tip() => ToolTipService.SetToolTip(combo,
            combo.SelectedIndex >= 0 && combo.SelectedIndex < choices.Count
                ? choices[combo.SelectedIndex].Label
                : null);
        Tip();
        combo.SelectionChanged += (_, _) => Tip();
        return combo;
    }

    /// <summary>The value behind a picker's chosen label, or null
    /// while nothing is chosen.</summary>
    private static string? Chosen(ComboBox combo, IReadOnlyList<Choice> choices) =>
        combo.SelectedIndex >= 0 && combo.SelectedIndex < choices.Count
            ? choices[combo.SelectedIndex].Value
            : null;

    private static TextBlock Caption(string text)
    {
        var caption = DeckUi.Text(text, 13, true, DeckUi.FaintBrush);
        caption.Margin = new Thickness(0, 18, 0, 8);
        return caption;
    }

    private string? Problem() =>
        CommandRules.CleanLabel(_label.Text) is null
            ? "Give the command a name the phone can show."
            : CommandRules.Problem(_held, Chosen(_key, _keys));

    private void RefreshChord()
    {
        foreach (var (modifier, button) in _modifiers)
        {
            EditorUi.PaintToggle(button, _held.HasFlag(modifier), filled: true);
        }

        var keyId = Chosen(_key, _keys);
        _preview.Text = keyId is null ? string.Empty : CommandRules.Detail(_held, keyId);
        var problem = Problem();
        var warning = problem is null ? CommandRules.Warning(_held, keyId) : null;
        _note.Text = problem ?? warning
            ?? "The tile reports that the shortcut was sent; what the program "
                + "in front does with it is that program's.";
        _note.Foreground = problem is not null || warning is not null
            ? DeckUi.AmberBrush
            : DeckUi.MutedBrush;
        _save.IsEnabled = problem is null;
    }
}
