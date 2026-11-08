using Orake.Client.Graphics;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The party frames (VB6 <c>DrawParty</c>): the leader in yellow and each member in white, with HP (GUI 16) and MP
/// (GUI 17) bars. VB6 drew them whenever we are in a party, whatever <c>GUI_PARTY</c>'s visibility (which stays off,
/// so the frames never take clicks).
/// </summary>
public sealed class PartyWindow(Hud hud) : HudWindow(hud, GuiWindowId.Party)
{
    /// <summary>VB6 <c>Party_HPWidth</c> and <c>Party_SPRWidth</c>.</summary>
    public const int HpWidth = 126, MpWidth = 126;

    /// <summary>VB6 <c>DrawParty</c>.</summary>
    public override void Draw()
    {
        var party = State.Party;
        if (party.Leader <= 0)
        {
            return;
        }

        // VB6 kept the last computed width when a member's vitals weren't known yet, starting from the window width.
        var width = Area.Width;
        DrawMember(party.Leader, 0, VbColors.Yellow, ref width);
        for (var i = 1; i <= MaxPartyMembers; i++)
        {
            var member = party.Members[i];
            if (member > 0 && member != party.Leader)
            {
                DrawMember(member, (i - 1) * 30, VbColors.White, ref width);
            }
        }
    }

    private void DrawMember(int player, int offsetY, int colour, ref int width)
    {
        if (player is < 1 or > MaxPlayers)
        {
            return;
        }

        var area = Area;
        var name = State.Players[player].Name.Trim();
        R.RenderText(name, area.X + 7 + 90 - (R.TextWidth(name) / 2), area.Y + 24 + offsetY, colour);
        var (hp, maxHp, mp, maxMp) = Vitals(player);
        if (hp > 0 && maxHp > 0)
        {
            width = GuiLayout.VbLong(hp / (double)maxHp * HpWidth);
        }

        R.RenderTexture(TextureSet.Gui, 16, area.X + 6, area.Y + 38 + offsetY, 0, 0, width, 8, width, 8);
        if (mp > 0 && maxMp > 0)
        {
            width = GuiLayout.VbLong(mp / (double)maxMp * MpWidth);
        }

        R.RenderTexture(TextureSet.Gui, 17, area.X + 6, area.Y + 47 + offsetY, 0, 0, width, 8, width, 8);
    }

    /// <summary>VB6 <c>GetPlayerVital</c>/<c>GetPlayerMaxVital</c>: PartyVitals when the server sent them, else the map player's vitals.</summary>
    private (int Hp, int MaxHp, int Mp, int MaxMp) Vitals(int player)
    {
        var party = State.PartyVitals;
        if (party.Max[player, 1] > 0)
        {
            return (party.Current[player, 1], party.Max[player, 1], party.Current[player, 2], party.Max[player, 2]);
        }

        var combat = State.Combat.Players[player];
        return (combat.Hp, combat.MaxHp, combat.Mp, combat.MaxMp);
    }
}
