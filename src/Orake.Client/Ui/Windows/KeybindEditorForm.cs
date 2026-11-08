using Microsoft.Xna.Framework;
using Orake.Client.Graphics;
using Orake.Client.Input;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;

namespace Orake.Client.Ui.Windows;

/// <summary>One action in the key binding editor: its caption and the binding array it edits (VB6 <c>txtXKey1</c>/<c>txtXKey2</c>).</summary>
/// <param name="Caption">The label on the form.</param>
/// <param name="Keys">The bindings (index 1 and 2, or one hotbar index).</param>
/// <param name="FirstIndex">The first index edited.</param>
/// <param name="Count">How many boxes: 2 (primary and secondary) or 1 (a hotbar key).</param>
public sealed record KeybindRow(string Caption, int[] Keys, int FirstIndex = 1, int Count = 2);

/// <summary>A frame of the editor (VB6 <c>fraGameplay</c>, <c>fraChat</c>, ...).</summary>
public sealed record KeybindGroup(string Caption, IReadOnlyList<KeybindRow> Rows);

/// <summary>
/// The logic of VB6 <c>frmKeybinds</c> without the drawing: it edits a working copy of the bindings
/// (<c>LoadMenuKeybinds</c>), a key pressed in the selected box becomes its binding (<c>Form_KeyDown</c> +
/// <c>HandleKeyPress</c>; a key without a name clears it), Save copies the copy back (<c>ApplyEditorKeybinds</c>).
/// </summary>
public sealed class KeybindEditorModel
{
    public KeybindEditorModel(KeyBindings current)
    {
        Working = new KeyBindings();
        Copy(current, Working);
        Groups = GroupsOf(Working);
    }

    /// <summary>The bindings being edited.</summary>
    public KeyBindings Working { get; }

    public IReadOnlyList<KeybindGroup> Groups { get; }

    /// <summary>VB6 <c>Keybind_Changed</c>.</summary>
    public bool Changed { get; private set; }

    /// <summary>The selected box (VB6 <c>Me.ActiveControl</c>), or null.</summary>
    public (KeybindRow Row, int Index)? Selected { get; private set; }

    /// <summary>VB6's frames and captions, in the form's order.</summary>
    public static IReadOnlyList<KeybindGroup> GroupsOf(KeyBindings k) =>
    [
        new("Gameplay",
        [
            new("Move Up", k.MoveUpKey), new("Move Left", k.MoveLeftKey), new("Move Down", k.MoveDownKey),
            new("Move Right", k.MoveRightKey), new("Attack/Interact", k.AttackKey), new("Sprint", k.SprintKey),
            new("Crawl/Show Items", k.CrawlKey), new("Pick Up", k.PickupKey), new("Rage Attack", k.RageKey),
            new("Cancel Transform", k.CancelTransformKey),
        ]),
        new("Chat", [new("Open Chat", k.ChatOnKey), new("Close Chat", k.ChatOffKey)]),
        new("Change Chat Channels",
        [
            new("Global Chat", k.GlobalChatKey), new("Map Chat", k.MapChatKey), new("Emote Chat", k.EmoteChatKey),
            new("Party Chat", k.PartyChatKey), new("Guild Chat", k.GuildChatKey),
        ]),
        new("Interface",
        [
            new("Inventory", k.InventoryKey), new("Spell Book", k.SpellsKey), new("Character Info", k.CharInfoKey),
            new("Options", k.OptionsKey), new("Quest Log", k.QuestsKey), new("Guild Tab", k.GuildKey),
            new("Pet Menu", k.PetKey), new("Edit Keybinds", k.KeybindsKey), new("Cycle Pages", k.CyclePageKey),
            new("Toggle Minimap", k.MinimapKey), new("Toggle GUI", k.GuiKey), new("Target Player", k.TargetKey),
        ]),
        new("External",
        [
            new("Go-To-Wiki Click", k.WikiKey), new("World Map", k.WorldMapKey), new("Shop", k.ShopKey),
            new("Screenshot", k.ScreenshotKey),
        ]),
        new("Hotbar", Enumerable.Range(1, 12).Select(i => new KeybindRow(i.ToString(System.Globalization.CultureInfo.InvariantCulture), k.HotbarKey, i, 1)).ToList()),
    ];

    /// <summary>Copies every binding from one set to another.</summary>
    public static void Copy(KeyBindings from, KeyBindings to)
    {
        var source = GroupsOf(from).SelectMany(g => g.Rows).ToList();
        var target = GroupsOf(to).SelectMany(g => g.Rows).ToList();
        for (var i = 0; i < source.Count; i++)
        {
            for (var n = 0; n < source[i].Count; n++)
            {
                target[i].Keys[source[i].FirstIndex + n] = source[i].Keys[source[i].FirstIndex + n];
            }
        }
    }

    /// <summary>
    /// The virtual-key code VB6's <c>Form_KeyDown</c> got for a MonoGame key: the left/right Shift, Ctrl and Alt keys
    /// are the plain VB6 ones; every other MonoGame key value is its Windows virtual-key code.
    /// </summary>
    public static int ToVirtualKey(XnaKeys key) => key switch
    {
        XnaKeys.LeftShift or XnaKeys.RightShift => KeyBindings.VkShift,
        XnaKeys.LeftControl or XnaKeys.RightControl => KeyBindings.VkControl,
        XnaKeys.LeftAlt or XnaKeys.RightAlt => KeyBindings.VkMenu,
        _ => (int)key,
    };

    /// <summary>
    /// VB6 <c>HandleKeyPress</c> then <c>ConvertKeybindToKeyCode</c>: the binding a pressed key gives (0 for a key the
    /// editor has no name for, which cleared the box in VB6).
    /// </summary>
    public static int BindingFor(int vk) => KeyBindings.ToDisplay(vk) is { Length: > 0 } name ? KeyBindings.FromDisplay(name) : 0;

    public void Select(KeybindRow row, int index) => Selected = (row, index);

    public void ClearSelection() => Selected = null;

    /// <summary>VB6 <c>Form_KeyDown</c>: the selected box takes the key. Returns whether a box was selected.</summary>
    public bool Capture(int vk)
    {
        if (Selected is not { } selected)
        {
            return false;
        }

        selected.Row.Keys[selected.Index] = BindingFor(vk);
        Changed = true;
        return true;
    }

    /// <summary>Clears a box (added: VB6 had no way to unbind a key short of resetting everything).</summary>
    public void Clear(KeybindRow row, int index)
    {
        row.Keys[index] = 0;
        Changed = true;
    }

    /// <summary>VB6 <c>cmdReset_Click</c>: every binding back to the defaults (saved at once by the form).</summary>
    public void ResetToDefaults()
    {
        Copy(new KeyBindings(), Working);
        Changed = false;
    }

    /// <summary>VB6 <c>ApplyEditorKeybinds</c>: the edited bindings become the game's.</summary>
    public void ApplyTo(KeyBindings target)
    {
        Copy(Working, target);
        Changed = false;
    }
}

/// <summary>
/// The key binding editor (VB6 <c>frmKeybinds</c>, opened by the keybinds key or the options window): click a box, then
/// press the key for it; right click clears a box. Save applies and writes <c>keybinds.ini</c>; Reset Defaults (after
/// asking) resets and saves; Cancel asks first when something changed. VB6's message boxes are asked inside the form.
/// </summary>
public sealed class KeybindEditorForm(Hud hud) : HudForm(hud)
{
    private const int RowHeight = 17, BoxWidth = 74, BoxHeight = 15, HeaderHeight = 20;

    private static readonly XnaKeys[] AllKeys = Enum.GetValues<XnaKeys>().Where(k => k != XnaKeys.None).Distinct().ToArray();

    private KeybindEditorModel _model = new(new KeyBindings());
    private Confirm _confirm;

    private enum Confirm
    {
        None,
        Reset,
        DiscardChanges,
    }

    public KeybindEditorModel Model => _model;

    private Rectangle Bounds
    {
        get
        {
            var (w, h) = (780, 470);
            return new Rectangle((R.ScreenWidth - w) / 2, (R.ScreenHeight - h) / 2, w, h);
        }
    }

    private Rectangle SaveButton => new(Bounds.X + 16, Bounds.Bottom - 34, 160, 24);

    private Rectangle ResetButton => new(Bounds.X + 310, Bounds.Bottom - 34, 160, 24);

    private Rectangle CancelButton => new(Bounds.Right - 176, Bounds.Bottom - 34, 160, 24);

    private Rectangle YesButton => new(Bounds.Center.X - 110, Bounds.Center.Y + 10, 100, 24);

    private Rectangle NoButton => new(Bounds.Center.X + 10, Bounds.Center.Y + 10, 100, 24);

    /// <summary>VB6 <c>Form_Load</c>: loads the current bindings into the boxes.</summary>
    protected override void Opened()
    {
        _model = new KeybindEditorModel(Hud.Keys);
        _confirm = Confirm.None;
    }

    public override void Update(double elapsedMs)
    {
        var input = Input;
        if (_confirm != Confirm.None)
        {
            if (input.LeftClicked && input.MouseIn(YesButton))
            {
                if (_confirm == Confirm.Reset)
                {
                    // VB6: ResetKeybinds, SaveKeybinds, ApplyEditorKeybinds, LoadKeybinds, LoadMenuKeybinds.
                    _model.ResetToDefaults();
                    _model.ApplyTo(Hud.Keys);
                    SaveKeys();
                    _confirm = Confirm.None;
                }
                else
                {
                    Close();
                }
            }
            else if (input.LeftClicked && input.MouseIn(NoButton))
            {
                _confirm = Confirm.None;
            }

            return;
        }

        if (input.LeftClicked || input.RightClicked)
        {
            if (input.LeftClicked && input.MouseIn(SaveButton))
            {
                // VB6 cmdSave_Click: ApplyEditorKeybinds, SaveKeybinds, hide.
                _model.ApplyTo(Hud.Keys);
                SaveKeys();
                Close();
                return;
            }

            if (input.LeftClicked && input.MouseIn(ResetButton))
            {
                _confirm = Confirm.Reset;
                return;
            }

            if (input.LeftClicked && input.MouseIn(CancelButton))
            {
                if (_model.Changed)
                {
                    _confirm = Confirm.DiscardChanges;
                }
                else
                {
                    Close();
                }

                return;
            }

            var hit = BoxAt(input.Mouse);
            if (hit is { } box)
            {
                if (input.RightClicked)
                {
                    _model.Clear(box.Row, box.Index);
                }
                else
                {
                    _model.Select(box.Row, box.Index);
                }
            }
            else
            {
                _model.ClearSelection();
            }
        }

        if (_model.Selected is not null)
        {
            foreach (var key in AllKeys)
            {
                if (input.Pressed(key))
                {
                    _model.Capture(KeybindEditorModel.ToVirtualKey(key));
                    break;
                }
            }
        }
    }

    public override void Draw()
    {
        var r = R;
        var bounds = Bounds;
        DrawFrame(bounds, "Customize Keybinds");
        foreach (var (group, area, rows) in Layout())
        {
            r.Outline(area, new Color(150, 150, 150));
            r.RenderText(group.Caption, area.X + 6, area.Y + 3, VbColors.Blue);
            if (group.Rows[0].Count == 2)
            {
                r.RenderText("Primary Key", area.X + 112, area.Y + 3, VbColors.DarkGrey);
                r.RenderText("Secondary Key", area.X + 190, area.Y + 3, VbColors.DarkGrey);
            }

            foreach (var (row, y) in rows)
            {
                var caption = row.Caption;
                r.RenderText(caption, area.X + 8, y + 1, VbColors.Black);
                for (var n = 0; n < row.Count; n++)
                {
                    var box = BoxRect(area, row, n, y);
                    var selected = _model.Selected is { } s && ReferenceEquals(s.Row, row) && s.Index == row.FirstIndex + n;
                    r.Fill(box, selected ? new Color(255, 255, 200) : Color.White);
                    r.Outline(box, selected ? new Color(10, 36, 106) : new Color(128, 128, 128));
                    var text = KeyBindings.ToDisplay(row.Keys[row.FirstIndex + n]);
                    r.RenderText(text, box.X + ((box.Width - r.TextWidth(text)) / 2f), box.Y + 1, VbColors.Black);
                }

                if (row.Caption == "Go-To-Wiki Click")
                {
                    r.RenderText("+", area.X + 186, y + 1, VbColors.Black);
                }
            }
        }

        r.RenderText("Click a box, then press a key. Right click clears a box.", bounds.X + 16, bounds.Bottom - 56, VbColors.DarkGrey);
        DrawButton(SaveButton, "Save");
        DrawButton(ResetButton, "Reset Defaults");
        DrawButton(CancelButton, "Cancel");

        if (_confirm != Confirm.None)
        {
            var question = _confirm == Confirm.Reset
                ? "Are you sure you want to reset all of your keybinds?"
                : "You have unsaved changes. Are you sure you want to exit?";
            var box = new Rectangle(bounds.Center.X - 220, bounds.Center.Y - 40, 440, 84);
            r.Fill(box, new Color(236, 233, 216));
            r.Outline(box, new Color(40, 40, 40), 2);
            r.RenderText(question, box.X + ((box.Width - r.TextWidth(question)) / 2f), box.Y + 14, VbColors.Black);
            DrawButton(YesButton, "Yes");
            DrawButton(NoButton, "No");
        }
    }

    private void SaveKeys()
    {
        try
        {
            Hud.Keys.Save(KeyBindings.DefaultPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Context.Log($"Could not save the key bindings: {ex.Message}");
        }
    }

    /// <summary>The frames in three columns: gameplay, chat and channels; interface and external; the hotbar.</summary>
    private IEnumerable<(KeybindGroup Group, Rectangle Area, List<(KeybindRow Row, int Y)> Rows)> Layout()
    {
        var bounds = Bounds;
        var groups = _model.Groups;
        int[][] columns = [[0, 1, 2], [3, 4], [5]];
        int[] widths = [282, 282, 170];
        var x = bounds.X + 12;
        for (var c = 0; c < columns.Length; c++)
        {
            var y = bounds.Y + 30;
            foreach (var index in columns[c])
            {
                var group = groups[index];
                var height = HeaderHeight + (group.Rows.Count * RowHeight) + 4;
                var area = new Rectangle(x, y, widths[c], height);
                var rows = group.Rows.Select((row, i) => (row, area.Y + HeaderHeight + (i * RowHeight))).ToList();
                yield return (group, area, rows);
                y += height + 8;
            }

            x += widths[c] + 10;
        }
    }

    private static Rectangle BoxRect(Rectangle area, KeybindRow row, int n, int y) =>
        row.Count == 1
            ? new Rectangle(area.X + 50, y, BoxWidth, BoxHeight)
            : new Rectangle(area.X + 110 + (n * (BoxWidth + 6)), y, BoxWidth, BoxHeight);

    private (KeybindRow Row, int Index)? BoxAt(Point mouse)
    {
        foreach (var (_, area, rows) in Layout())
        {
            foreach (var (row, y) in rows)
            {
                for (var n = 0; n < row.Count; n++)
                {
                    if (BoxRect(area, row, n, y).Contains(mouse))
                    {
                        return (row, row.FirstIndex + n);
                    }
                }
            }
        }

        return null;
    }

    private void DrawButton(Rectangle area, string caption)
    {
        var hover = Input.MouseIn(area);
        R.Fill(area, hover ? new Color(225, 225, 225) : new Color(212, 208, 200));
        R.Outline(area, new Color(64, 64, 64));
        R.RenderText(caption, area.X + ((area.Width - R.TextWidth(caption)) / 2f), area.Y + 5, VbColors.Black);
    }
}
