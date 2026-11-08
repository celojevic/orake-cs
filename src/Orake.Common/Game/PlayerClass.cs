using static Orake.Common.Game.GameConstants;
using Orake.Common.Persistence;

namespace Orake.Common.Game;

/// <summary>A playable class, loaded from data/classes.ini (VB6 <c>ClassRec</c>).</summary>
public sealed class PlayerClass
{
    public string Name = string.Empty;
    public readonly int[] Stats = new int[StatCount + 1];
    /// <summary>0-based list of selectable sprites.</summary>
    public int[] MaleSprites = [0];
    /// <summary>0-based list of selectable sprites.</summary>
    public int[] FemaleSprites = [0];
    /// <summary>1-based (index 0 unused).</summary>
    public int[] StartItems = [0];
    /// <summary>1-based (index 0 unused).</summary>
    public int[] StartValues = [0];
    /// <summary>1-based (index 0 unused).</summary>
    public int[] StartSpells = [0];
    public byte Next;

    public int StartItemCount => StartItems.Length - 1;

    public int StartSpellCount => StartSpells.Length - 1;

    private static readonly (Stat Stat, string Key)[] IniStats =
    [
        (Stat.Attack, "Attack"), (Stat.Archery, "Archery"), (Stat.Endurance, "Endurance"), (Stat.Sorcery, "Sorcery"),
        (Stat.Woodcutting, "Woodcutting"), (Stat.Mining, "Mining"), (Stat.Fishing, "Fishing"), (Stat.Crafting, "Crafting"),
        (Stat.Alchemy, "Alchemy"), (Stat.Cooking, "Cooking"), (Stat.Smithing, "Smithing"), (Stat.Gathering, "Gathering"),
    ];

    /// <summary>Reads CLASS1..CLASS{count} the way VB6 <c>LoadClasses</c> does.</summary>
    public static PlayerClass[] LoadAll(IniFile ini, int count = MaxClasses)
    {
        var classes = new PlayerClass[count + 1];
        classes[0] = new PlayerClass();
        for (var i = 1; i <= count; i++)
        {
            classes[i] = Load(ini, $"CLASS{i}");
        }

        return classes;
    }

    private static PlayerClass Load(IniFile ini, string section)
    {
        var playerClass = new PlayerClass
        {
            Name = ini.Get(section, "Name"),
            MaleSprites = ParseList(ini.Get(section, "MaleSprite")),
            FemaleSprites = ParseList(ini.Get(section, "FemaleSprite")),
            Next = VbConvert.ValByte(ini.Get(section, "Next")),
        };

        foreach (var (stat, key) in IniStats)
        {
            playerClass.Stats[(int)stat] = VbConvert.ValInt(ini.Get(section, key));
        }

        // VB6 only reads the entries when the count is 1..MAX_PLAYER_INVENTORY.
        var itemCount = VbConvert.ValInt(ini.Get(section, "StartItemCount"));
        if (itemCount is >= 1 and <= MaxPlayerInventory)
        {
            playerClass.StartItems = new int[itemCount + 1];
            playerClass.StartValues = new int[itemCount + 1];
            for (var x = 1; x <= itemCount; x++)
            {
                playerClass.StartItems[x] = VbConvert.ValInt(ini.Get(section, $"StartItem{x}"));
                playerClass.StartValues[x] = VbConvert.ValInt(ini.Get(section, $"StartValue{x}"));
            }
        }

        var spellCount = VbConvert.ValInt(ini.Get(section, "StartSpellCount"));
        if (spellCount is >= 1 and <= MaxPlayerInventory)
        {
            playerClass.StartSpells = new int[spellCount + 1];
            for (var x = 1; x <= spellCount; x++)
            {
                playerClass.StartSpells[x] = VbConvert.ValInt(ini.Get(section, $"StartSpell{x}"));
            }
        }

        return playerClass;
    }

    /// <summary>VB6 <c>Split</c> + <c>Val</c>. (VB6 crashes on an empty list; here it is simply empty.)</summary>
    private static int[] ParseList(string text) =>
        text.Length == 0 ? [] : text.Split(',').Select(VbConvert.ValInt).ToArray();
}
