using System.Globalization;
using Orake.Common.Game;
using Orake.Common.Text;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.DevSuite.Forms;

/// <summary>
/// VB6 DevSuite <c>frmMain.picAdmin</c> ("Other commands"): kick, ban, warps, marks, captcha, access, sprite and
/// item spawning.
/// </summary>
public sealed partial class OtherCommandsForm : VbForm
{
    public OtherCommandsForm(DevSuiteHost host)
        : base(host, "Other commands", FormWidth, FormHeight)
    {
        InitializeComponent();
        _command1.Click += () => MarkCommand(name => Client.Admin.SendMark(name, Number(_txtMark.Text)));
        _command2.Click += () => MarkCommand(name => Client.Admin.SendRemoveMark(name, Number(_txtMark.Text)));
        _command3.Click += () => MarkCommand(Client.Admin.SendCaptcha);
        _cmdAWarp2Me.Click += () => NameCommand(AccessLevel.Mapper, Client.Admin.SendWarpToMe);
        _cmdAWarpMe2.Click += () => NameCommand(AccessLevel.Mapper, Client.Admin.SendWarpMeTo);
        _cmdABan.Click += () => NameCommand(AccessLevel.Mapper, n => Client.Admin.SendBan(n));
        _cmdAKick.Click += () => NameCommand(AccessLevel.Monitor, n => Client.Admin.SendKick(n));
        _cmdAWarp.Click += Warp;
        _cmdASprite.Click += SetSprite;
        _cmdAAccess.Click += SetAccess;
        _cmdASpawn.Click += Spawn;
        _scrlAAmount.Change += () => _lblAAmount.Caption = "Amount: " + _scrlAAmount.Value;
        _scrlAItem.Max = MaxItems;
        _scrlAItem.Change += ItemChanged;
        _txtitemnum.Change += () =>
        {
            // VB6 txtitemnum_KeyUp: typing a number moves the scroll bar.
            if (VbString.Trim(_txtitemnum.Text).Length > 0 && int.TryParse(_txtitemnum.Text.Trim(), out var n))
            {
                _scrlAItem.Value = n;
            }
        };
    }

    /// <summary>VB6 <c>mnuOtherCommands_Click</c>: shows the panel and refreshes the item (<c>scrlAItem_Change</c>).</summary>
    public void Open()
    {
        Show();
        ItemChanged();
    }

    private byte Access => State.Me?.Access ?? 0;

    private static int Number(string text) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static bool IsNumeric(string text) => double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private string TargetName => VbString.Trim(_txtAName.Text);

    private void NameCommand(AccessLevel need, Action<string> send)
    {
        if (Access < (byte)need || TargetName.Length < 1)
        {
            return;
        }

        send(TargetName);
    }

    /// <summary>VB6 <c>Command1/2/3_Click</c>: marks need a name and an amount (VB6 converted a non-number with an error).</summary>
    private void MarkCommand(Action<string> send)
    {
        if (Access < (byte)AccessLevel.Monitor || TargetName.Length < 1 || VbString.Trim(_txtMark.Text).Length < 1 || !IsNumeric(_txtMark.Text))
        {
            return;
        }

        send(_txtAName.Text);
    }

    private void Warp()
    {
        if (Access < (byte)AccessLevel.Mapper || VbString.Trim(_txtAMap.Text).Length < 1 || !IsNumeric(_txtAMap.Text))
        {
            return;
        }

        var n = Number(_txtAMap.Text);
        if (n > 0 && n <= MaxMaps)
        {
            Client.Admin.SendWarpTo(n);
        }
        else
        {
            Host.Hud.CreateBattleMsg("Invalid map number.", ChatColor.Red);
        }
    }

    /// <summary>
    /// VB6 <c>cmdASprite_Click</c>. The DevSuite sent only the sprite number, which the server read as a name; it now
    /// sets our own sprite the way the game client's admin panel does.
    /// </summary>
    private void SetSprite()
    {
        if (Access < (byte)AccessLevel.Mapper || VbString.Trim(_txtASprite.Text).Length < 1 || !IsNumeric(_txtASprite.Text) || State.Me is not { } me)
        {
            return;
        }

        Client.Admin.SendSetSprite(me.Name, Number(_txtASprite.Text));
    }

    private void SetAccess()
    {
        if (Access < (byte)AccessLevel.Creator || TargetName.Length < 2 || IsNumeric(TargetName) || !IsNumeric(_txtAAccess.Text))
        {
            return;
        }

        var level = Number(_txtAAccess.Text);
        if (level is >= 0 and <= (int)AccessLevel.Creator)
        {
            Client.Admin.SendSetAccess(TargetName, (AccessLevel)level);
        }
    }

    private void Spawn()
    {
        if (Access < (byte)AccessLevel.Creator || !IsNumeric(_txtitemnum.Text))
        {
            return;
        }

        Client.Admin.SendSpawnItem(Number(_txtitemnum.Text), _scrlAAmount.Value);
    }

    /// <summary>VB6 <c>scrlAItem_Change</c>: the amount only matters for currency and stackable items.</summary>
    private void ItemChanged()
    {
        var n = _scrlAItem.Value;
        if (_txtitemnum.Text.Trim() != n.ToString(CultureInfo.InvariantCulture))
        {
            _txtitemnum.Text = n.ToString(CultureInfo.InvariantCulture);
        }

        var item = State.Items.Definitions[n];
        _lblAItem.Caption = "Item: " + VbString.Trim(item.Name);
        _scrlAAmount.Enabled = item.Type == (byte)ItemType.Currency || item.Stackable != 0;
    }
}
