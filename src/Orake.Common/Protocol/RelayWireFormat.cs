using static Orake.Common.Game.GameConstants;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Text;

namespace Orake.Common.Protocol;

/// <summary>Which VB6 program's encoding quirks to reproduce.</summary>
public enum RelayStyle
{
    /// <summary>The main server: <c>TrimToNull</c> on most text; empty wire strings leave fixed fields unset (nulls).</summary>
    MainServer,

    /// <summary>A game server: <c>Trim$</c> on most text; empty wire strings blank fixed fields (spaces).</summary>
    GameServer,
}

/// <summary>
/// Wire layout of the account, bank and guild data relayed between game servers through the main server.
/// Field order matches the VB6 programs exactly; <see cref="RelayStyle"/> selects the small differences in how
/// each program trims text, so the C# programs produce byte-identical packets.
/// </summary>
public static class RelayWireFormat
{
    public static Account ReadAccount(PacketReader reader, RelayStyle style = RelayStyle.MainServer)
    {
        var account = new Account
        {
            Login = ReadFixed(reader, AccountLength, style),
            Password = ReadFixed(reader, NameLength, style),
            Access = reader.ReadByte(),
        };

        for (var i = 1; i <= MaxPlayerCharacters; i++)
        {
            ReadCharacter(reader, account.Characters[i], style);
        }

        account.IsMember = reader.ReadByte();
        account.DateCount = ReadFixed(reader, NameLength, style);
        account.MacAddress = reader.ReadString();
        account.Hdid = reader.ReadString();
        account.Warns = reader.ReadByte();
        account.IsFrozen = reader.ReadByte();
        account.PoisonWarsCooldown = reader.ReadByte();
        account.PoisonWarsTimer = reader.ReadInt32();
        account.EmailAddress = ReadFixed(reader, EmailLength, style);

        for (var i = 1; i <= MaxPlayerFriends; i++)
        {
            account.BlockedPlayers[i] = ReadFixed(reader, AccountLength, style);
        }

        return account;
    }

    public static void WriteAccount(PacketWriter writer, Account account, RelayStyle style = RelayStyle.MainServer)
    {
        var trim = TrimFor(style);
        writer.WriteString(trim(account.Login));
        writer.WriteString(trim(account.Password));
        writer.WriteByte(account.Access);

        for (var i = 1; i <= MaxPlayerCharacters; i++)
        {
            WriteCharacter(writer, account.Characters[i], trim);
        }

        writer.WriteByte(account.IsMember);
        writer.WriteString(trim(account.DateCount));
        writer.WriteString(style == RelayStyle.GameServer ? VbString.Trim(account.MacAddress) : account.MacAddress);
        writer.WriteString(style == RelayStyle.GameServer ? VbString.Trim(account.Hdid) : account.Hdid);
        writer.WriteByte(account.Warns);
        writer.WriteByte(account.IsFrozen);
        writer.WriteByte(account.PoisonWarsCooldown);
        writer.WriteInt32(account.PoisonWarsTimer);
        writer.WriteString(account.EmailAddress);

        for (var i = 1; i <= MaxPlayerFriends; i++)
        {
            writer.WriteString(account.BlockedPlayers[i]);
        }
    }

    public static Bank ReadBank(PacketReader reader, RelayStyle style = RelayStyle.MainServer)
    {
        var bank = new Bank();
        for (var i = 1; i <= MaxBank; i++)
        {
            bank.Items[i].ItemNum = reader.ReadInt32();
            bank.Items[i].Value = reader.ReadInt32();
            ReadRandomItem(reader, bank.RandomItems[i], style);
        }

        return bank;
    }

    public static void WriteBank(PacketWriter writer, Bank bank)
    {
        for (var i = 1; i <= MaxBank; i++)
        {
            writer.WriteInt32(bank.Items[i].ItemNum);
            writer.WriteInt32(bank.Items[i].Value);
            WriteRandomItem(writer, bank.RandomItems[i], VbString.Trim);
        }
    }

    public static Guild ReadGuild(PacketReader reader, RelayStyle style = RelayStyle.MainServer)
    {
        var guild = new Guild
        {
            InUse = reader.ReadBool(),
            Name = reader.ReadString(),
            Tag = ReadFixed(reader, GuildTagLength, style),
            FileId = reader.ReadInt32(),
        };

        for (var i = 1; i <= MaxGuildMembers; i++)
        {
            var member = guild.Members[i];
            member.Used = reader.ReadBool();
            member.UserLogin = reader.ReadString();
            member.UserName = reader.ReadString();
            member.Founder = reader.ReadBool();
            member.Online = reader.ReadBool();
            member.Rank = reader.ReadInt16();
            member.Comment = ReadFixed(reader, GuildTextLength, style);
        }

        for (var i = 1; i <= MaxGuildRanks; i++)
        {
            var rank = guild.Ranks[i];
            rank.Used = reader.ReadBool();
            rank.Name = reader.ReadString();
            for (var p = 1; p <= MaxGuildRankPermissions; p++)
            {
                rank.Permissions[p] = reader.ReadByte();
            }
        }

        guild.Welcome = ReadFixed(reader, GuildTextLength, style);
        guild.RecruitRank = reader.ReadInt16();
        guild.Color = reader.ReadInt16();
        return guild;
    }

    public static void WriteGuild(PacketWriter writer, Guild guild)
    {
        writer.WriteBool(guild.InUse);
        writer.WriteString(guild.Name);
        writer.WriteString(guild.Tag);
        writer.WriteInt32(guild.FileId);

        for (var i = 1; i <= MaxGuildMembers; i++)
        {
            var member = guild.Members[i];
            writer.WriteBool(member.Used);
            writer.WriteString(member.UserLogin);
            writer.WriteString(member.UserName);
            writer.WriteBool(member.Founder);
            writer.WriteBool(member.Online);
            writer.WriteInt16(member.Rank);
            writer.WriteString(member.Comment);
        }

        for (var i = 1; i <= MaxGuildRanks; i++)
        {
            var rank = guild.Ranks[i];
            writer.WriteBool(rank.Used);
            writer.WriteString(rank.Name);
            for (var p = 1; p <= MaxGuildRankPermissions; p++)
            {
                writer.WriteByte(rank.Permissions[p]);
            }
        }

        writer.WriteString(guild.Welcome);
        writer.WriteInt16(guild.RecruitRank);
        writer.WriteInt16(guild.Color);
    }

    private static Func<string?, string> TrimFor(RelayStyle style) =>
        style == RelayStyle.MainServer ? VbString.TrimToNull : VbString.Trim;

    private static string ReadFixed(PacketReader reader, int length, RelayStyle style) =>
        style == RelayStyle.MainServer
            ? reader.ReadFixedString(length)
            : VbString.ToFixed(reader.ReadString(), length);

    private static void ReadCharacter(PacketReader reader, Character character, RelayStyle style)
    {
        character.Name = ReadFixed(reader, AccountLength, style);
        character.Sex = reader.ReadByte();
        character.Class = reader.ReadInt32();
        character.Sprite = reader.ReadInt32();
        character.Level = reader.ReadByte();
        character.PK = reader.ReadByte();
        character.IsMember = reader.ReadByte();
        character.GuildFileId = reader.ReadInt32();
        character.GuildMemberId = reader.ReadInt32();

        for (var i = 1; i <= MaxQuests; i++)
        {
            character.Quests[i].Status = reader.ReadInt32();
            character.Quests[i].ActualTask = reader.ReadInt32();
            character.Quests[i].CurrentCount = reader.ReadInt32();
        }

        for (var i = 1; i <= VitalCount; i++)
        {
            character.Vitals[i] = reader.ReadInt32();
        }

        // Unlike the account file, the wire interleaves the three stat arrays.
        for (var i = 1; i <= StatCount; i++)
        {
            character.Stats[i] = reader.ReadInt32();
            character.StatExp[i] = reader.ReadInt32();
            character.StatToNextLevel[i] = reader.ReadInt32();
        }

        for (var i = 1; i <= EquipmentCount; i++)
        {
            character.Equipment[i] = reader.ReadInt32();
        }

        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            character.Inventory[i].ItemNum = reader.ReadInt32();
            character.Inventory[i].Value = reader.ReadInt32();
        }

        for (var i = 1; i <= MaxPlayerSpells; i++)
        {
            character.Spells[i] = reader.ReadInt32();
        }

        for (var i = 1; i <= MaxHotbar; i++)
        {
            character.Hotbar[i].Slot = reader.ReadInt32();
            character.Hotbar[i].SlotType = reader.ReadByte();
        }

        character.Map = reader.ReadInt32();
        character.X = reader.ReadByte();
        character.Y = reader.ReadByte();
        character.Dir = reader.ReadByte();

        for (var i = 1; i <= MaxEventSwitches; i++)
        {
            character.Switches[i] = reader.ReadByte();
        }

        for (var i = 1; i <= MaxEventVariables; i++)
        {
            character.Variables[i] = reader.ReadInt32();
        }

        character.BootMap = reader.ReadInt32();
        character.BootX = reader.ReadByte();
        character.BootY = reader.ReadByte();

        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            ReadRandomItem(reader, character.RandomInventory[i], style);
        }

        for (var i = 1; i <= EquipmentCount; i++)
        {
            ReadRandomItem(reader, character.RandomEquipment[i], style);
        }

        character.SpriteOld = reader.ReadInt32();

        for (var i = 1; i <= MaxPlayerSpells; i++)
        {
            character.SpellUses[i] = reader.ReadInt32();
        }

        for (var i = 1; i <= MaxEvents; i++)
        {
            character.EventOpen[i] = reader.ReadByte();
        }

        character.Spec = reader.ReadByte();

        for (var i = 1; i <= MaxPlayerFriends; i++)
        {
            character.Friends[i] = ReadFixed(reader, NameLength, style);
        }

        character.AmountOfFriends = reader.ReadInt32();

        for (var i = 1; i <= MaxEvents; i++)
        {
            character.EventGraphic[i] = reader.ReadByte();
        }

        var pet = character.Pet;
        pet.Name = ReadFixed(reader, NameLength, style);
        pet.Sprite = reader.ReadInt32();
        pet.Health = reader.ReadInt32();
        pet.Mana = reader.ReadInt32();
        pet.Level = reader.ReadInt32();

        for (var i = 1; i <= StatCount; i++)
        {
            pet.Stats[i] = reader.ReadInt32();
        }

        for (var i = 1; i <= MaxPetSpells; i++)
        {
            pet.Spells[i] = reader.ReadInt32();
        }

        pet.X = reader.ReadInt32();
        pet.Y = reader.ReadInt32();
        pet.Dir = reader.ReadInt32();
        pet.MaxHp = reader.ReadInt32();
        pet.MaxMp = reader.ReadInt32();
        pet.Alive = reader.ReadBool();
        pet.AttackBehaviour = reader.ReadInt32();
        pet.Range = reader.ReadInt32();
        pet.AdoptiveStats = reader.ReadBool();

        character.Threshold = reader.ReadByte();
        character.TenSecondLogoutTimer = reader.ReadInt32();
        character.Flag = reader.ReadInt32();
        character.TotalMarks = reader.ReadInt32();
        character.Marks = reader.ReadInt32();
        character.KillCount = reader.ReadInt32();
        character.ItemLeft = reader.ReadInt32();
        character.ItemRight = reader.ReadInt32();
    }

    private static void WriteCharacter(PacketWriter writer, Character character, Func<string?, string> trim)
    {
        writer.WriteString(character.Name);
        writer.WriteByte(character.Sex);
        writer.WriteInt32(character.Class);
        writer.WriteInt32(character.Sprite);
        writer.WriteByte(character.Level);
        writer.WriteByte(character.PK);
        writer.WriteByte(character.IsMember);
        writer.WriteInt32(character.GuildFileId);
        writer.WriteInt32(character.GuildMemberId);

        for (var i = 1; i <= MaxQuests; i++)
        {
            writer.WriteInt32(character.Quests[i].Status);
            writer.WriteInt32(character.Quests[i].ActualTask);
            writer.WriteInt32(character.Quests[i].CurrentCount);
        }

        for (var i = 1; i <= VitalCount; i++)
        {
            writer.WriteInt32(character.Vitals[i]);
        }

        for (var i = 1; i <= StatCount; i++)
        {
            writer.WriteInt32(character.Stats[i]);
            writer.WriteInt32(character.StatExp[i]);
            writer.WriteInt32(character.StatToNextLevel[i]);
        }

        for (var i = 1; i <= EquipmentCount; i++)
        {
            writer.WriteInt32(character.Equipment[i]);
        }

        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            writer.WriteInt32(character.Inventory[i].ItemNum);
            writer.WriteInt32(character.Inventory[i].Value);
        }

        for (var i = 1; i <= MaxPlayerSpells; i++)
        {
            writer.WriteInt32(character.Spells[i]);
        }

        for (var i = 1; i <= MaxHotbar; i++)
        {
            writer.WriteInt32(character.Hotbar[i].Slot);
            writer.WriteByte(character.Hotbar[i].SlotType);
        }

        writer.WriteInt32(character.Map);
        writer.WriteByte(character.X);
        writer.WriteByte(character.Y);
        writer.WriteByte(character.Dir);

        for (var i = 1; i <= MaxEventSwitches; i++)
        {
            writer.WriteByte(character.Switches[i]);
        }

        for (var i = 1; i <= MaxEventVariables; i++)
        {
            writer.WriteInt32(character.Variables[i]);
        }

        writer.WriteInt32(character.BootMap);
        writer.WriteByte(character.BootX);
        writer.WriteByte(character.BootY);

        for (var i = 1; i <= MaxPlayerInventory; i++)
        {
            WriteRandomItem(writer, character.RandomInventory[i], trim);
        }

        for (var i = 1; i <= EquipmentCount; i++)
        {
            WriteRandomItem(writer, character.RandomEquipment[i], VbString.Trim);
        }

        writer.WriteInt32(character.SpriteOld);

        for (var i = 1; i <= MaxPlayerSpells; i++)
        {
            writer.WriteInt32(character.SpellUses[i]);
        }

        for (var i = 1; i <= MaxEvents; i++)
        {
            writer.WriteByte(character.EventOpen[i]);
        }

        writer.WriteByte(character.Spec);

        for (var i = 1; i <= MaxPlayerFriends; i++)
        {
            writer.WriteString(trim(character.Friends[i]));
        }

        writer.WriteInt32(character.AmountOfFriends);

        for (var i = 1; i <= MaxEvents; i++)
        {
            writer.WriteByte(character.EventGraphic[i]);
        }

        var pet = character.Pet;
        writer.WriteString(trim(pet.Name));
        writer.WriteInt32(pet.Sprite);
        writer.WriteInt32(pet.Health);
        writer.WriteInt32(pet.Mana);
        writer.WriteInt32(pet.Level);

        for (var i = 1; i <= StatCount; i++)
        {
            writer.WriteInt32(pet.Stats[i]);
        }

        for (var i = 1; i <= MaxPetSpells; i++)
        {
            writer.WriteInt32(pet.Spells[i]);
        }

        writer.WriteInt32(pet.X);
        writer.WriteInt32(pet.Y);
        writer.WriteInt32(pet.Dir);
        writer.WriteInt32(pet.MaxHp);
        writer.WriteInt32(pet.MaxMp);
        writer.WriteBool(pet.Alive);
        writer.WriteInt32(pet.AttackBehaviour);
        writer.WriteInt32(pet.Range);
        writer.WriteBool(pet.AdoptiveStats);

        writer.WriteByte(character.Threshold);
        writer.WriteInt32(character.TenSecondLogoutTimer);
        writer.WriteInt32(character.Flag);
        writer.WriteInt32(character.TotalMarks);
        writer.WriteInt32(character.Marks);
        writer.WriteInt32(character.KillCount);
        writer.WriteInt32(character.ItemLeft);
        writer.WriteInt32(character.ItemRight);
    }

    private static void ReadRandomItem(PacketReader reader, RandomItemStats item, RelayStyle style)
    {
        item.Prefix = ReadFixed(reader, NameLength, style);
        item.Suffix = ReadFixed(reader, NameLength, style);
        for (var i = 1; i <= StatCount; i++)
        {
            item.Stats[i] = reader.ReadInt32();
        }

        item.Rarity = reader.ReadInt32();
        item.Damage = reader.ReadInt32();
        item.Speed = reader.ReadInt32();
    }

    private static void WriteRandomItem(PacketWriter writer, RandomItemStats item, Func<string?, string> trim)
    {
        writer.WriteString(trim(item.Prefix));
        writer.WriteString(trim(item.Suffix));
        for (var i = 1; i <= StatCount; i++)
        {
            writer.WriteInt32(item.Stats[i]);
        }

        writer.WriteInt32(item.Rarity);
        writer.WriteInt32(item.Damage);
        writer.WriteInt32(item.Speed);
    }
}
