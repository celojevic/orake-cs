using Microsoft.Xna.Framework;
using Orake.Client.Core.Features;
using Orake.Client.DevSuite.Forms;
using Orake.Client.Graphics;
using Orake.Client.Ui;
using Orake.Common.Game;

namespace Orake.Client.DevSuite;

/// <summary>
/// The DevSuite (VB6 <c>DevSuite.exe</c>, <c>frmMain</c>'s menus): the game with a menu bar and the editor forms over
/// it. Forms take the mouse and keyboard before the HUD and the world; the front form gets the keyboard.
/// </summary>
public sealed class DevSuiteHost
{
    private readonly List<VbForm> _forms = [];
    private readonly Dictionary<EditorKind, Func<VbForm>> _editorFactories = new();
    private readonly Dictionary<EditorKind, VbForm> _editors = new();
    private OtherCommandsForm? _otherCommands;
    private Action? _pendingOpen;

    public DevSuiteHost(ClientContext context, Hud hud)
    {
        Context = context;
        Hud = hud;
        Menu = new DevSuiteMenu(this);
        context.Client.Editors.EditorOpened += OpenEditor;
        context.Client.Events.EnteredGame += () => context.Client.Editors.SendDevSuite();
    }

    public ClientContext Context { get; }

    public Hud Hud { get; }

    public DevSuiteMenu Menu { get; }

    /// <summary>The form in front (it gets the keyboard), or null.</summary>
    public VbForm? Front => _forms.LastOrDefault(f => f.Visible);

    public IReadOnlyList<VbForm> Forms => _forms;

    /// <summary>The editor of a kind, created the first time it is needed.</summary>
    public T Editor<T>(EditorKind kind) where T : VbForm => (T)Editor(kind);

    public VbForm Editor(EditorKind kind)
    {
        if (!_editors.TryGetValue(kind, out var form))
        {
            form = _editorFactories.TryGetValue(kind, out var make) ? make() : throw new InvalidOperationException($"No {kind} editor.");
            _editors[kind] = form;
            Register(form);
        }

        return form;
    }

    /// <summary>Registers the form an editor packet opens.</summary>
    /// <summary>The map editor, once opened.</summary>
    public Forms.MapEditorForm? MapEditor => _forms.OfType<Forms.MapEditorForm>().FirstOrDefault();

    /// <summary>Whether a point is on the menu bar or a visible form (not on the map).</summary>
    public bool IsOverUi(Microsoft.Xna.Framework.Point p) =>
        p.Y < DevSuiteMenu.Height || _forms.Any(f => f.Visible && f.Area.Contains(p));

    public void RegisterEditor(EditorKind kind, Func<VbForm> make) => _editorFactories[kind] = make;

    public void Register(VbForm form)
    {
        if (!_forms.Contains(form))
        {
            _forms.Add(form);
        }
    }

    public void BringToFront(VbForm form)
    {
        _forms.Remove(form);
        _forms.Add(form);
    }

    /// <summary>VB6 <c>Handle*Editor</c>: the server allowed an editor.</summary>
    private void OpenEditor(EditorKind kind)
    {
        if (_editorFactories.ContainsKey(kind) && Editor(kind) is IEditorForm editor)
        {
            editor.Open();
        }
    }

    /// <summary>
    /// VB6 <c>mnuEdit*_Click</c>: asks the server for an editor when our access is high enough (maps and pets need
    /// a mapper, the rest a developer). The event editor first fetches the switch and variable names and every
    /// event, the recipe editor every recipe.
    /// </summary>
    public void RequestEditor(EditorKind kind)
    {
        var need = kind is EditorKind.Map or EditorKind.Pet ? AccessLevel.Mapper : AccessLevel.Developer;
        if ((Context.State.Me?.Access ?? 0) < (byte)need)
        {
            return;
        }

        var client = Context.Client;
        if (kind == EditorKind.Event)
        {
            client.EventSystem.SendRequestSwitchesAndVariables();
            client.EventSystem.SendRequestEventsData();
        }
        else if (kind == EditorKind.Recipe)
        {
            client.Crafting.SendRequestRecipes();
        }

        client.Editors.SendRequestEdit(kind);
    }

    /// <summary>The entry an editor shows first when it opens (<c>--open-window editor:item:5</c>, for screenshots).</summary>
    public int? StartIndex { get; set; }

    /// <summary>
    /// <c>--open-window</c> names for the DevSuite: <c>editor:kind[:index]</c> and <c>othercommands</c>. False for other names.
    /// </summary>
    public bool OpenByName(string spec)
    {
        var parts = spec.Split(':');
        if (parts[0].Equals("othercommands", StringComparison.OrdinalIgnoreCase))
        {
            ToggleOtherCommands();
            return true;
        }

        if (!parts[0].Equals("editor", StringComparison.OrdinalIgnoreCase) || parts.Length < 2 || !Enum.TryParse<EditorKind>(parts[1], true, out var kind))
        {
            return false;
        }

        // Asked once we know our access (the player data comes after entering the game).
        _pendingOpen = () =>
        {
            StartIndex = parts.Length > 2 && int.TryParse(parts[2], out var index) ? index : null;
            RequestEditor(kind);
        };
        return true;
    }

    /// <summary>VB6 <c>mnuOtherCommands_Click</c>: shows or hides the admin commands (<c>picAdmin</c>).</summary>
    public void ToggleOtherCommands()
    {
        if (_otherCommands is null)
        {
            _otherCommands = new OtherCommandsForm(this);
            Register(_otherCommands);
        }

        if (_otherCommands.Visible)
        {
            _otherCommands.Hide();
        }
        else
        {
            _otherCommands.Open();
        }
    }

    /// <summary>Takes the input for the menu and the forms (before the HUD and the world).</summary>
    public void Update(double elapsedMs)
    {
        var input = Context.Input;
        if (Context.State.Me is null)
        {
            return;
        }

        if (_pendingOpen is { } open && !Context.State.GettingMap)
        {
            _pendingOpen = null;
            open();
        }

        Menu.Update(input);

        // A click on a form behind another lifts it to the front first.
        if ((input.LeftClicked || input.RightClicked) && !input.MouseHandled)
        {
            var hit = _forms.LastOrDefault(f => f.Visible && f.Area.Contains(input.Mouse));
            if (hit is not null && hit != Front)
            {
                BringToFront(hit);
            }
        }

        var front = Front;
        foreach (var form in _forms.Where(f => f.Visible).Reverse().ToList())
        {
            form.Update(input, elapsedMs, form == front);
        }

        foreach (var form in _forms.OfType<IEditorForm>())
        {
            form.AfterFormsUpdate(elapsedMs);
        }
    }

    /// <summary>Drawn over the world, before the HUD (the map editor's marks).</summary>
    public void DrawOverWorld(Renderer r)
    {
        foreach (var form in _forms.OfType<IEditorForm>())
        {
            form.DrawOverWorld(r);
        }
    }

    /// <summary>The forms and the menu, over everything.</summary>
    public void Draw(Renderer r)
    {
        if (Context.State.Me is null)
        {
            return;
        }

        foreach (var form in _forms.Where(f => f.Visible).ToList())
        {
            form.Draw(r, Context.Input);
        }

        Menu.Draw(r, Context.Input);
    }
}

/// <summary>An editor form the server opens (VB6 <c>Handle*Editor</c>).</summary>
public interface IEditorForm
{
    /// <summary>VB6 <c>Handle*Editor</c>: fills the form and shows it.</summary>
    void Open();

    /// <summary>After every form had its input (the map editor paints the map with what the forms left).</summary>
    void AfterFormsUpdate(double elapsedMs)
    {
    }

    void DrawOverWorld(Renderer r)
    {
    }
}

/// <summary>VB6 <c>frmMain</c>'s menu bar: Editors, Miscellaneous, Client tools, Other commands.</summary>
public sealed class DevSuiteMenu
{
    public const int Height = 18;

    private readonly DevSuiteHost _host;
    private readonly List<(string Title, List<MenuItem> Items, Action? Click)> _menus = [];
    private int _open = -1;

    public DevSuiteMenu(DevSuiteHost host)
    {
        _host = host;
        var client = host.Context.Client;
        _menus.Add(("Editors", Enum.GetValues<EditorKind>().Select(k => new MenuItem(EditorCaption(k), () => host.RequestEditor(k))).ToList(), null));
        _menus.Add(("Miscellaneous",
        [
            new("Map Report", () => { if (Access >= (byte)AccessLevel.Mapper) client.Admin.SendMapReport(); }),
            new("Map Respawn", () => { if (Access >= (byte)AccessLevel.Mapper) client.Admin.SendMapRespawn(); }),
            new("Delete Ban list", () => { if (Access >= (byte)AccessLevel.Creator) client.Admin.SendBanDestroy(); }),
            new("Level Up", () => { if (Access >= (byte)AccessLevel.Developer) client.Admin.SendRequestLevelUp(); }),
        ], null));
        var context = host.Context;
        _menus.Add(("Client tools",
        [
            new("Make invisible", client.Admin.SendInvisible),
            new("GUI", () => host.Hud.HideGui = !host.Hud.HideGui, () => !host.Hud.HideGui),
            new("Player/NPC names", () => context.HideNames = !context.HideNames, () => !context.HideNames),
            new("Info", () => host.Hud.Commands.ShowFps = !host.Hud.Commands.ShowFps, () => host.Hud.Commands.ShowFps),
            new("Collisions", () => context.CollisionDisabled = !context.CollisionDisabled, () => !context.CollisionDisabled),
            new("Night", () =>
            {
                if (context.Map is { } map)
                {
                    map.NightDisabled = !map.NightDisabled;
                }
            }, () => context.Map?.NightDisabled != true),
        ], null));
        _menus.Add(("Other commands", [], host.ToggleOtherCommands));
    }

    private byte Access => _host.Context.State.Me?.Access ?? 0;

    private static string EditorCaption(EditorKind kind) => kind == EditorKind.Npc ? "NPC" : kind.ToString();

    private sealed record MenuItem(string Caption, Action Click, Func<bool>? Checked = null);

    private Rectangle TitleRect(Renderer r, int index)
    {
        var x = 4;
        for (var i = 0; i < index; i++)
        {
            x += r.TextWidth(_menus[i].Title) + 16;
        }

        return new Rectangle(x, 0, r.TextWidth(_menus[index].Title) + 16, Height);
    }

    private Rectangle ItemsRect(Renderer r, int index)
    {
        var title = TitleRect(r, index);
        var items = _menus[index].Items;
        var width = Math.Max(120, items.Count == 0 ? 0 : items.Max(i => r.TextWidth(i.Caption)) + 34);
        return new Rectangle(title.X, Height, width, (items.Count * ItemHeight(r)) + 4);
    }

    private static int ItemHeight(Renderer r) => r.Fonts.Default.LineHeight + 6;

    internal void Update(Input.InputState input)
    {
        var r = _host.Context.Renderer;
        if (_open >= 0)
        {
            var items = ItemsRect(r, _open);
            if (input.MouseIn(items))
            {
                if (input.LeftClicked)
                {
                    var i = (input.Mouse.Y - items.Y - 2) / ItemHeight(r);
                    var menu = _menus[_open];
                    _open = -1;
                    if (i >= 0 && i < menu.Items.Count)
                    {
                        menu.Items[i].Click();
                    }
                }

                input.MouseHandled = true;
                return;
            }

            // Moving along the bar switches the open menu.
            for (var m = 0; m < _menus.Count; m++)
            {
                if (input.MouseIn(TitleRect(r, m)) && _menus[m].Click is null)
                {
                    _open = m;
                }
            }
        }

        if (!input.LeftClicked && !input.RightClicked)
        {
            if (input.Mouse.Y < Height && input.ScrollDelta != 0)
            {
                input.MouseHandled = true;
            }

            return;
        }

        var wasOpen = _open;
        _open = -1;
        if (input.Mouse.Y >= Height || !input.LeftClicked)
        {
            if (wasOpen >= 0 || input.Mouse.Y < Height)
            {
                input.MouseHandled = true; // a click that closes a menu does nothing else, like Windows
            }

            return;
        }

        input.MouseHandled = true;
        for (var m = 0; m < _menus.Count; m++)
        {
            if (input.MouseIn(TitleRect(r, m)))
            {
                if (_menus[m].Click is { } click)
                {
                    click();
                }
                else if (wasOpen != m)
                {
                    _open = m;
                }

                return;
            }
        }
    }

    internal void Draw(Renderer r, Input.InputState input)
    {
        r.Fill(new Rectangle(0, 0, r.ScreenWidth, Height), VbControl.Face);
        r.Fill(new Rectangle(0, Height - 1, r.ScreenWidth, 1), VbControl.Shadow);
        var lh = r.Fonts.Default.LineHeight;
        for (var m = 0; m < _menus.Count; m++)
        {
            var t = TitleRect(r, m);
            if (m == _open || (input.MouseIn(t) && _open < 0))
            {
                r.Fill(t, m == _open ? VbControl.Selection : new Color(225, 222, 215));
            }

            r.RenderText(r.Fonts.Default, _menus[m].Title, t.X + 8, (Height - lh) / 2, m == _open ? Color.White : Color.Black);
        }

        if (_open < 0)
        {
            return;
        }

        var items = ItemsRect(r, _open);
        r.Fill(items, VbControl.Face);
        r.Outline(items, VbControl.DarkShadow);
        var ih = ItemHeight(r);
        var list = _menus[_open].Items;
        for (var i = 0; i < list.Count; i++)
        {
            var row = new Rectangle(items.X + 2, items.Y + 2 + (i * ih), items.Width - 4, ih);
            var hover = input.MouseIn(row);
            if (hover)
            {
                r.Fill(row, VbControl.Selection);
            }

            var color = hover ? Color.White : Color.Black;
            if (list[i].Checked?.Invoke() == true)
            {
                r.RenderText(r.Fonts.Default, "x", row.X + 6, row.Y + ((ih - lh) / 2), color);
            }

            r.RenderText(r.Fonts.Default, list[i].Caption, row.X + 20, row.Y + ((ih - lh) / 2), color);
        }
    }
}
