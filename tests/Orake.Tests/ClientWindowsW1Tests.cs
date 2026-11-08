using Orake.Client.Input;
using Orake.Client.Ui;
using Orake.Client.Ui.Windows;
using Orake.Common.Game;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;

namespace Orake.Tests;

/// <summary>
/// The logic of the player's own windows and small dialogs (W1): option persistence (VB6 SaveOptions/LoadOptions),
/// the currency box's amounts, inventory/spell/equipment/skill hit tests and drag rules, the key binding editor and
/// the name and bug report checks.
/// </summary>
public sealed class ClientWindowsW1Tests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "orake-w1-tests", Guid.NewGuid().ToString("N"));

    public ClientWindowsW1Tests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // ---- Options (VB6 SaveOptions / LoadOptions) ----

    [Fact]
    public void OptionsAreCreatedWithTheDefaultsWhenThereIsNoFile()
    {
        var path = Path.Combine(_directory, "config.ini");
        var options = GameOptions.LoadOrCreate(path);

        Assert.True(options.Music);
        Assert.True(options.Sound);
        Assert.True(options.UsernameOn);
        Assert.False(options.DisableAuto);
        Assert.False(options.MuteGlobal);
        Assert.Equal(100, options.MusicVolume);
        Assert.Equal(100, options.SoundVolume);
        Assert.Equal(0, options.Resolution);
        Assert.True(File.Exists(path));
        Assert.Contains("[Options]", File.ReadAllLines(path));
    }

    [Fact]
    public void OptionsRoundTrip()
    {
        var path = Path.Combine(_directory, "config.ini");
        var options = new GameOptions
        {
            Music = false, Sound = false, UsernameOn = false, DisableAuto = true, MuteGlobal = true, MusicVolume = 30, SoundVolume = 70, Resolution = 3,
        };
        options.Save(path);

        var loaded = GameOptions.LoadOrCreate(path);
        Assert.False(loaded.Music);
        Assert.False(loaded.Sound);
        Assert.False(loaded.UsernameOn);
        Assert.True(loaded.DisableAuto);
        Assert.True(loaded.MuteGlobal);
        Assert.Equal(30, loaded.MusicVolume);
        Assert.Equal(70, loaded.SoundVolume);
        Assert.Equal(3, loaded.Resolution);
    }

    [Fact]
    public void OptionsReadVb6FilesAndKeepTheirOtherKeys()
    {
        // VB6 wrote numbers with Str$ (a leading space) and kept the login in the same section.
        var path = Path.Combine(_directory, "config.ini");
        File.WriteAllLines(path,
        [
            "[Options]", "Username=bob", "Password=secret", "SavePass= 1", "Music= 0", "Sound= 1", "UsernameOn= 0",
            "DisableAuto= 1", "MusicVol= 40", "SoundVol= 90", "MuteGlobal= 0", "Resolution= 2", "", "[Other]", "Key=Value",
        ]);

        var options = GameOptions.LoadOrCreate(path);
        Assert.False(options.Music);
        Assert.False(options.UsernameOn);
        Assert.True(options.DisableAuto);
        Assert.Equal(40, options.MusicVolume);
        Assert.Equal(90, options.SoundVolume);
        Assert.Equal(2, options.Resolution);

        options.MuteGlobal = true;
        options.Save(path);
        var lines = File.ReadAllLines(path);
        Assert.Contains("Username=bob", lines);
        Assert.Contains("Password=secret", lines);
        Assert.Contains("MuteGlobal=1", lines);
        Assert.Contains("Key=Value", lines);
        Assert.Single(lines, l => l.StartsWith("Music=", StringComparison.Ordinal));
        Assert.True(Array.IndexOf(lines, "MuteGlobal=1") < Array.IndexOf(lines, "[Other]"));
    }

    [Fact]
    public void BadOptionValuesKeepTheirDefaults()
    {
        var path = Path.Combine(_directory, "config.ini");
        File.WriteAllLines(path, ["[Options]", "Music=yes", "MusicVol=250", "Resolution=-4"]);

        var options = GameOptions.LoadOrCreate(path);
        Assert.True(options.Music);
        Assert.Equal(100, options.MusicVolume);
        Assert.Equal(0, options.Resolution);
    }

    [Fact]
    public void OptionButtonsStepLikeVb6()
    {
        Assert.Equal(100, OptionsWindow.StepVolume(100, louder: true));
        Assert.Equal(90, OptionsWindow.StepVolume(100, louder: false));
        Assert.Equal(0, OptionsWindow.StepVolume(0, louder: false));
        Assert.Equal(0, OptionsWindow.StepResolution(3, right: true));
        Assert.Equal(3, OptionsWindow.StepResolution(0, right: false));
        Assert.Equal((1280, 720), GameOptions.ResolutionSize(3));
        Assert.Equal((800, 600), GameOptions.ResolutionSize(0));
    }

    // ---- Currency box (VB6 Currency_MouseUp / HandleKeyPresses) ----

    [Fact]
    public void CurrencyAmountsAreClampedToTheStack()
    {
        var stack = new CurrencyItem(InventoryValue: 50, BankValue: 7, Stackable: true, Noted: false);
        Assert.Equal(new CurrencyResult(CurrencyOutcome.Send, 20), CurrencyInput.Resolve(CurrencyMenu.Drop, "20", stack));
        Assert.Equal(50, CurrencyInput.Resolve(CurrencyMenu.Drop, "999999999999", stack).Amount);
        Assert.Equal(1, CurrencyInput.Resolve(CurrencyMenu.Drop, "0", stack).Amount);
        Assert.Equal(1, CurrencyInput.Resolve(CurrencyMenu.Drop, "-5", stack).Amount);
        Assert.Equal(7, CurrencyInput.Resolve(CurrencyMenu.Withdraw, "100", stack).Amount);
        Assert.Equal(7, CurrencyInput.Resolve(CurrencyMenu.AddAuction, "100", stack).Amount);
        Assert.Equal(12, CurrencyInput.Resolve(CurrencyMenu.Sell, " 12 ", stack).Amount);
    }

    [Fact]
    public void CurrencyRejectsTextThatIsNotAnAmount()
    {
        var stack = new CurrencyItem(50, 0, true, false);
        Assert.Equal(CurrencyOutcome.Invalid, CurrencyInput.Resolve(CurrencyMenu.Drop, "abc", stack).Outcome);
        Assert.Equal(CurrencyInput.InvalidMessage, CurrencyInput.Resolve(CurrencyMenu.Drop, "abc", stack).Message);
        Assert.Equal(CurrencyOutcome.Nothing, CurrencyInput.Resolve(CurrencyMenu.Drop, "", stack).Outcome);
        Assert.Equal(CurrencyOutcome.Nothing, CurrencyInput.Resolve(CurrencyMenu.Drop, "   ", stack).Outcome);

        // A leading N passes VB6's check for every menu; outside the bank it is Val("N5") = 0, so 1.
        Assert.Equal(new CurrencyResult(CurrencyOutcome.Send, 1), CurrencyInput.Resolve(CurrencyMenu.Drop, "N5", stack));

        // Offering in a trade needs a real number.
        Assert.Equal(CurrencyOutcome.Nothing, CurrencyInput.Resolve(CurrencyMenu.Trade, "N5", stack).Outcome);
        Assert.Equal(5, CurrencyInput.Resolve(CurrencyMenu.Trade, "5", stack).Amount);
    }

    [Fact]
    public void NotedDepositsAndWithdrawals()
    {
        var noted = new CurrencyItem(InventoryValue: 30, BankValue: 40, Stackable: true, Noted: true);
        Assert.Equal(new CurrencyResult(CurrencyOutcome.Send, 10, Noted: true), CurrencyInput.Resolve(CurrencyMenu.Deposit, "n10", noted));
        Assert.Equal(30, CurrencyInput.Resolve(CurrencyMenu.Deposit, "N500", noted).Amount);
        Assert.Equal(1, CurrencyInput.Resolve(CurrencyMenu.Deposit, "N", noted).Amount);
        Assert.Equal(new CurrencyResult(CurrencyOutcome.Send, 40, Noted: true), CurrencyInput.Resolve(CurrencyMenu.Withdraw, "N99", noted));

        var plain = noted with { Noted = false };
        Assert.Equal(CurrencyOutcome.Refused, CurrencyInput.Resolve(CurrencyMenu.Deposit, "N5", plain).Outcome);
        Assert.Equal(CurrencyOutcome.Refused, CurrencyInput.Resolve(CurrencyMenu.Withdraw, "N5", plain).Outcome);
        Assert.Equal(new CurrencyResult(CurrencyOutcome.Send, 5), CurrencyInput.Resolve(CurrencyMenu.Deposit, "5", plain));
    }

    [Fact]
    public void UnstackableItemsUseVb6sInventoryTotal()
    {
        // VB6 GetPlayerInvItemTotalValue counted the inventory's slots.
        var sword = new CurrencyItem(InventoryValue: 0, BankValue: 0, Stackable: false, Noted: false);
        Assert.Equal(CurrencyInput.InventoryTotalValue, CurrencyInput.Resolve(CurrencyMenu.Deposit, "100", sword).Amount);
        Assert.Equal(CurrencyInput.InventoryTotalValue, CurrencyInput.Resolve(CurrencyMenu.Sell, "100", sword).Amount);
    }

    [Theory]
    [InlineData("12", 12)]
    [InlineData(" 1 2", 12)]
    [InlineData("3abc", 3)]
    [InlineData("2.5", 2.5)]
    [InlineData("-4", -4)]
    [InlineData("1e3", 1000)]
    [InlineData("abc", 0)]
    [InlineData("", 0)]
    public void ValMatchesVb6(string text, double expected) => Assert.Equal(expected, CurrencyInput.Val(text));

    [Fact]
    public void FractionsRoundLikeAVb6Long()
    {
        Assert.Equal(2, CurrencyInput.Clamp(2.5, 10));
        Assert.Equal(4, CurrencyInput.Clamp(3.5, 10));
        Assert.Equal(10, CurrencyInput.Clamp(10.4, 10));
        Assert.True(CurrencyInput.IsNumeric("1,000"));
        Assert.False(CurrencyInput.IsNumeric("1x"));
    }

    // ---- Inventory (VB6 IsInvItem, Inventory_MouseUp, DrawInventory) ----

    [Fact]
    public void InventorySlotsAreHitLikeVb6()
    {
        var area = new GuiLayout(800, 600)[GuiWindowId.Inventory]; // (549, 350)
        Assert.Equal(1, InventoryWindow.SlotAt(area, 549 + 5, 350 + 26, _ => true));
        Assert.Equal(1, InventoryWindow.SlotAt(area, 549 + 5 + 32, 350 + 26 + 32, _ => true)); // both edges inclusive
        Assert.Equal(2, InventoryWindow.SlotAt(area, 549 + 5 + 35, 350 + 26, _ => true));
        Assert.Equal(8, InventoryWindow.SlotAt(area, 549 + 5, 350 + 26 + 35, _ => true));
        Assert.Equal(35, InventoryWindow.SlotAt(area, 549 + 5 + (6 * 35) + 10, 350 + 26 + (4 * 35) + 10, _ => true));
        Assert.Equal(0, InventoryWindow.SlotAt(area, 549 + 5 + 33, 350 + 26, _ => true)); // the gap between slots
        Assert.Equal(0, InventoryWindow.SlotAt(area, 549, 350, _ => true));

        // Empty slots only count when asked for (dropping a dragged item).
        Assert.Equal(0, InventoryWindow.SlotAt(area, 549 + 5, 350 + 26, slot => slot != 1));
        Assert.Equal(1, InventoryWindow.SlotAt(area, 549 + 5, 350 + 26, slot => slot != 1, emptySlot: true));
    }

    [Fact]
    public void DraggedItemsMoveOnlyOutsideTradesBanksAndShops()
    {
        Assert.Equal(5, InventoryWindow.DropTarget(dragSlot: 3, targetSlot: 5, inTrade: false, inBank: false, inShop: false));
        Assert.Equal(0, InventoryWindow.DropTarget(0, 5, false, false, false));
        Assert.Equal(0, InventoryWindow.DropTarget(3, 0, false, false, false));
        Assert.Equal(0, InventoryWindow.DropTarget(3, 5, inTrade: true, false, false));
        Assert.Equal(0, InventoryWindow.DropTarget(3, 5, false, inBank: true, false));
        Assert.Equal(0, InventoryWindow.DropTarget(3, 5, false, false, inShop: true));
    }

    [Fact]
    public void StackAmountColours()
    {
        Assert.Equal(Orake.Client.Graphics.VbColors.White, InventoryWindow.StackColour(999_999));
        Assert.Equal(Orake.Client.Graphics.VbColors.Yellow, InventoryWindow.StackColour(1_000_000));
        Assert.Equal(Orake.Client.Graphics.VbColors.BrightGreen, InventoryWindow.StackColour(10_000_000));
        Assert.Equal("1m", Tooltips.ConvertCurrency(1_500_000));
    }

    // ---- Spell book (VB6 IsPlayerSpell) ----

    [Fact]
    public void SpellSlotsArePerPage()
    {
        var area = new GuiLayout(800, 600)[GuiWindowId.Spells];
        Assert.Equal(1, SpellsWindow.SlotAt(area, page: 0, area.X + 5, area.Y + 26));
        Assert.Equal(36, SpellsWindow.SlotAt(area, page: 1, area.X + 5, area.Y + 26));
        Assert.Equal(70, SpellsWindow.SlotAt(area, page: 1, area.X + 5 + (6 * 35), area.Y + 26 + (4 * 35)));
        Assert.Equal(0, SpellsWindow.SlotAt(area, page: 0, area.X + 1, area.Y + 1));
    }

    // ---- Character (VB6 IsEqItem, IsSkill, DrawCharacter) ----

    [Fact]
    public void EquipmentSlotsSitWhereVb6DrewThem()
    {
        var area = new GuiWindow { X = 100, Y = 200, Width = 251, Height = 202 };
        Assert.Equal((new Microsoft.Xna.Framework.Point(162, 285), 10), CharacterWindow.EquipmentSlotLayout(area, EquipmentSlot.Armor));
        Assert.Equal(new Microsoft.Xna.Framework.Point(122, 285), CharacterWindow.EquipmentSlotLayout(area, EquipmentSlot.Weapon).Position);
        Assert.Equal(new Microsoft.Xna.Framework.Point(100 + 41 + 120, 285), CharacterWindow.EquipmentSlotLayout(area, EquipmentSlot.CostumeRing).Position);
        Assert.Equal(new Microsoft.Xna.Framework.Point(100 + 61 + 120, 245), CharacterWindow.EquipmentSlotLayout(area, EquipmentSlot.Cosmetic).Position);

        Assert.Equal((int)EquipmentSlot.Armor, CharacterWindow.EquipmentSlotAt(area, 170, 290, _ => true));
        Assert.Equal(0, CharacterWindow.EquipmentSlotAt(area, 170, 290, slot => slot != EquipmentSlot.Armor)); // nothing worn there
    }

    [Fact]
    public void SkillCellsMapToStats()
    {
        var area = new GuiWindow { X = 0, Y = 0, Width = 251, Height = 202 };
        Assert.Equal((int)Stat.Attack, CharacterWindow.SkillAt(area, 10, 50));
        Assert.Equal((int)Stat.Endurance, CharacterWindow.SkillAt(area, 10, 45 + (38 * 3) + 5));
        Assert.Equal((int)Stat.Fishing, CharacterWindow.SkillAt(area, 70, 50));
        Assert.Equal((int)Stat.Smithing, CharacterWindow.SkillAt(area, 130, 45 + (38 * 3) + 5));
        Assert.Equal((int)Stat.Slayer, CharacterWindow.SkillAt(area, 190, 45 + 38 + 5));
        Assert.Equal(0, CharacterWindow.SkillAt(area, 190, 45 + (38 * 2) + 5)); // the kills/total cells aren't skills
        Assert.Equal(0, CharacterWindow.SkillAt(area, 2, 50));
    }

    [Fact]
    public void CharacterFiguresAreFormattedLikeVb6()
    {
        Assert.Equal(50, CharacterWindow.ProgressPercent(50, 100));
        Assert.Equal(0, CharacterWindow.ProgressPercent(50, 0));
        Assert.Equal(2, CharacterWindow.ProgressPercent(1, 40)); // 2.5 rounds to even
        Assert.Equal("1,234,567", CharacterWindow.FormatThousands(1_234_567));
        Assert.Equal(string.Empty, CharacterWindow.FormatThousands(0));
        Assert.Equal(135, CharacterWindow.MaxStat((int)Stat.Attack));
        Assert.Equal(105, CharacterWindow.MaxStat((int)Stat.Endurance));
        Assert.Equal(200, CharacterWindow.MaxStat((int)Stat.Mining));
        Assert.Equal("Woodcutting", CharacterWindow.StatName((int)Stat.Woodcutting));
    }

    // ---- Key binding editor (VB6 frmKeybinds) ----

    [Fact]
    public void KeybindEditorCapturesTheSelectedBox()
    {
        var keys = new KeyBindings();
        var editor = new KeybindEditorModel(keys);
        var attack = editor.Groups.SelectMany(g => g.Rows).Single(r => r.Caption == "Attack/Interact");
        Assert.False(editor.Capture('Z')); // nothing selected

        editor.Select(attack, 2);
        Assert.True(editor.Capture(KeybindEditorModel.ToVirtualKey(XnaKeys.Z)));
        Assert.True(editor.Changed);
        Assert.Equal('Z', editor.Working.AttackKey[2]);
        Assert.Equal('F', keys.AttackKey[2]); // not applied until saved

        editor.ApplyTo(keys);
        Assert.Equal('Z', keys.AttackKey[2]);
        Assert.False(editor.Changed);
    }

    [Fact]
    public void KeybindEditorMapsModifierKeysAndClearsUnnamedKeys()
    {
        Assert.Equal(KeyBindings.VkShift, KeybindEditorModel.ToVirtualKey(XnaKeys.RightShift));
        Assert.Equal(KeyBindings.VkControl, KeybindEditorModel.ToVirtualKey(XnaKeys.LeftControl));
        Assert.Equal(KeyBindings.VkMenu, KeybindEditorModel.ToVirtualKey(XnaKeys.LeftAlt));
        Assert.Equal(KeyBindings.VkF1 + 2, KeybindEditorModel.BindingFor(KeybindEditorModel.ToVirtualKey(XnaKeys.F3)));

        var editor = new KeybindEditorModel(new KeyBindings());
        var hotbar = editor.Groups.Single(g => g.Caption == "Hotbar").Rows[2];
        editor.Select(hotbar, 3);
        editor.Capture(KeybindEditorModel.ToVirtualKey(XnaKeys.VolumeUp)); // a key VB6's editor had no name for
        Assert.Equal(0, editor.Working.HotbarKey[3]);

        editor.Clear(editor.Groups[0].Rows[0], 1);
        Assert.Equal(0, editor.Working.MoveUpKey[1]);
        editor.ResetToDefaults();
        Assert.Equal('W', editor.Working.MoveUpKey[1]);
        Assert.Equal('3', editor.Working.HotbarKey[3]);
    }

    [Fact]
    public void KeybindEditorCoversEveryBinding()
    {
        // Every binding round-trips through the editor's rows.
        var custom = new KeyBindings();
        var rows = KeybindEditorModel.GroupsOf(custom).SelectMany(g => g.Rows).ToList();
        var value = 1;
        foreach (var row in rows)
        {
            for (var n = 0; n < row.Count; n++)
            {
                row.Keys[row.FirstIndex + n] = value++;
            }
        }

        var path1 = Path.Combine(_directory, "a.ini");
        var path2 = Path.Combine(_directory, "b.ini");
        custom.Save(path1);
        var copy = new KeyBindings();
        new KeybindEditorModel(custom).ApplyTo(copy);
        copy.Save(path2);
        Assert.Equal(File.ReadAllText(path1), File.ReadAllText(path2));
        Assert.Equal(6, KeybindEditorModel.GroupsOf(custom).Count);
    }

    // ---- Change name and bug report checks ----

    [Fact]
    public void NewNamesAreCheckedLikeVb6()
    {
        Assert.Null(ChangeNameWindow.ValidateName("Bob_2"));
        Assert.Null(ChangeNameWindow.ValidateName("Sir Bob"));
        Assert.Equal(string.Empty, ChangeNameWindow.ValidateName("  "));
        Assert.StartsWith("Invalid name", ChangeNameWindow.ValidateName("Bob!"));
        Assert.StartsWith("Character name must", ChangeNameWindow.ValidateName("Al"));
        Assert.StartsWith("Character name must", ChangeNameWindow.ValidateName("Abcdefghijklm"));
    }

    [Fact]
    public void BugReportsNeedADescriptionAndAnAnswer()
    {
        Assert.Null(BugReportForm.Validate(BugReportForm.Placeholder, true));
        Assert.Null(BugReportForm.Validate(string.Empty, true));
        Assert.Null(BugReportForm.Validate("It crashed", null));
        Assert.Equal("Yes", BugReportForm.Validate("It crashed", true));
        Assert.Equal("No", BugReportForm.Validate("It crashed", false));
    }
}
