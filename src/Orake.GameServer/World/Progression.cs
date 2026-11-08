using Microsoft.Extensions.Options;
using Orake.Common.Game;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Experience, levels, buffs and the per-second player timers (VB6 GivePlayerEXP, CheckPlayerLevelUp, ApplyBuff,
/// PotionLogic and the BuffTimer / tmr1000 blocks of ServerLoop).
/// </summary>
public sealed class Progression : IGameTicker
{
    private const int LevelUpAnimation = 150;

    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GameWorld _world;
    private readonly GamePackets _packets;
    private readonly PlayerStats _stats;
    private readonly bool _pvp;
    private long _nextSecond;

    public Progression(ClientSessions sessions, GameContent content, GameWorld world, GamePackets packets, PlayerStats stats, IOptions<GameServerOptions> options)
    {
        _stats = stats;
        _sessions = sessions;
        _content = content;
        _world = world;
        _packets = packets;
        _pvp = options.Value.PvP;
    }

    /// <summary>The highest level a stat can reach (VB6 <c>SetPlayerLevel</c>).</summary>
    public static int MaxLevel(Stat stat) => stat switch
    {
        Stat.Endurance => 105,
        Stat.Attack or Stat.Archery or Stat.Sorcery => 135,
        _ => 200,
    };

    /// <summary>VB6 <c>GivePlayerEXP</c>: applies the level penalties, world blessings and endurance bonus.</summary>
    public void GiveExperience(ClientSession session, Stat stat, int exp)
    {
        var c = session.Character;
        if (c is null || stat is < Stat.Attack or > Stat.Slayer)
        {
            return;
        }

        var level = c.Stats[(int)stat];
        var softCap = stat == Stat.Endurance ? 100 : stat is Stat.Attack or Stat.Archery or Stat.Sorcery ? 120 : int.MaxValue;
        if (level >= MaxLevel(stat))
        {
            return;
        }

        if (level > softCap)
        {
            exp /= 5;
            if (exp <= 0)
            {
                return;
            }
        }

        double amount = exp;
        var moral = c.Map is > 0 and <= GameConstants.MaxMaps ? (MapMoral)_content.Maps[c.Map].Moral : MapMoral.None;
        if (_pvp)
        {
            if (moral != MapMoral.Safe && moral != MapMoral.NpcSingle && _world.WorldBless)
            {
                amount = PlayerStats.CLng(amount + (amount * 0.1));
            }

            if (_world.WorldBless2)
            {
                amount = PlayerStats.CLng(amount + (amount * 0.5));
            }
        }
        else if (_world.WorldBless && _world.WorldBless2)
        {
            amount = PlayerStats.CLng(amount + (amount * 0.8)); // additive: 30% + 50%
        }
        else if (_world.WorldBless)
        {
            amount = PlayerStats.CLng(amount + (amount * 0.3));
        }
        else if (_world.WorldBless2)
        {
            amount = PlayerStats.CLng(amount + (amount * 0.5));
        }

        if (stat == Stat.Endurance && c.Level > 59)
        {
            amount = PlayerStats.CLng(amount * 2.3);
        }

        c.StatExp[(int)stat] = (int)Math.Min(c.StatExp[(int)stat] + amount, int.MaxValue);
        _packets.Experience(session);
        CheckLevelUp(session, stat);
    }

    /// <summary>VB6 <c>CheckPlayerLevelUp</c>: rolls levels over and recomputes the combat level.</summary>
    public void CheckLevelUp(ClientSession session, Stat stat)
    {
        var c = session.Character!;
        var gained = 0;
        while (c.StatExp[(int)stat] >= c.StatToNextLevel[(int)stat])
        {
            var rollover = c.StatExp[(int)stat] - c.StatToNextLevel[(int)stat];
            if (c.Stats[(int)stat] + 1 > MaxLevel(stat))
            {
                return;
            }

            c.Stats[(int)stat]++;
            c.StatExp[(int)stat] = rollover;
            PlayerStats.SetNextLevel(c, stat);
            _packets.Animation(c.Map, LevelUpAnimation, c.X, c.Y - 2);
            gained++;
        }

        session.HighStat = HighestCombatStat(session);
        var level = 0.0;
        foreach (var s in new[] { Stat.Attack, Stat.Archery, Stat.Sorcery })
        {
            if ((int)s != session.HighStat)
            {
                level += PlayerStats.RawStat(session, s) / 8.0;
            }
        }

        level += PlayerStats.RawStat(session, (Stat)session.HighStat) / 4.0;
        level += PlayerStats.RawStat(session, Stat.Endurance) / 2.0;
        var total = PlayerStats.CLng((float)level); // VB6 assigns a Single to a Long
        if (total <= GameConstants.MaxPlayerLevels)
        {
            c.Level = (byte)total;
        }

        if (gained == 0)
        {
            return;
        }

        var skill = stat.ToString();
        var newLevel = c.Stats[(int)stat];
        _packets.PlayerMsg(session, gained == 1
            ? $"You have gained {Grammar.WithArticle(skill)} level! You are now level {newLevel}."
            : $"You have gained {gained} {skill} levels! You are now level {newLevel}.", ChatColor.White);

        if (session.Access <= (byte)AccessLevel.Monitor && newLevel == MaxLevel(stat))
        {
            _packets.GlobalMsg($"{session.Name} is now level {newLevel} {skill}! Congratulate them on this great achievement!", ChatColor.Yellow);
        }

        _packets.Experience(session);
        _sessions.SendToMap(c.Map, _packets.PlayerData(session));
        StatLevelledUp?.Invoke(session);
    }

    /// <summary>The highest of Attack, Archery and Sorcery, ties keeping the earlier stat (VB6 <c>highStat</c>).</summary>
    public static int HighestCombatStat(ClientSession session)
    {
        var best = session.HighStat is (int)Stat.Attack or (int)Stat.Archery or (int)Stat.Sorcery ? session.HighStat : (int)Stat.Attack;
        foreach (var stat in new[] { Stat.Attack, Stat.Archery, Stat.Sorcery })
        {
            if (PlayerStats.RawStat(session, (Stat)best) < PlayerStats.RawStat(session, stat))
            {
                best = (int)stat;
            }
        }

        return best;
    }

    public static int FindOpenBuffSlot(ClientSession session)
    {
        for (var i = 1; i <= GameConstants.MaxBuffs; i++)
        {
            if (session.Buffs[i] == BuffType.None)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>VB6 <c>ApplyBuff</c>.</summary>
    public void ApplyBuff(ClientSession session, BuffType type, int durationSeconds, int amount, int itemNum = 0, int spellNum = 0)
    {
        var slot = FindOpenBuffSlot(session);
        if (slot > 0)
        {
            session.Buffs[slot] = type;
            session.BuffTimers[slot] = durationSeconds;
            session.BuffValues[slot] = amount;
        }

        if (type == BuffType.AddHp)
        {
            SetVital(session, Vital.Hp, session.Character!.Vitals[(int)Vital.Hp] + amount);
        }

        if (type == BuffType.AddMp)
        {
            SetVital(session, Vital.Mp, session.Character!.Vitals[(int)Vital.Mp] + amount);
        }

        _packets.Stats(session);
        _packets.Vital(session, Vital.Hp);
        _packets.Vital(session, Vital.Mp);
        _packets.Buff(session, slot, type, durationSeconds, amount, itemNum, spellNum);
    }

    /// <summary>VB6 <c>SetPlayerVital</c>: clamped to 0..max.</summary>
    public void SetVital(ClientSession session, Vital vital, int value)
    {
        session.Character!.Vitals[(int)vital] = Math.Clamp(value, 0, Math.Max(_stats.MaxVital(session, vital), 0));
    }

    public void Tick(long now)
    {
        if (now < _nextSecond)
        {
            return;
        }

        _nextSecond = now + 1000;
        foreach (var session in _sessions.Playing.ToList())
        {
            var c = session.Character!;
            if (c.TenSecondLogoutTimer > 0)
            {
                c.TenSecondLogoutTimer--;
                _packets.LogoutTimer(session);
            }

            for (var i = 1; i <= GameConstants.MaxBuffs; i++)
            {
                if (session.BuffTimers[i] <= 0 || --session.BuffTimers[i] > 0)
                {
                    continue;
                }

                session.BuffValues[i] = 0;
                session.Buffs[i] = BuffType.None;
                if (session.Transformed)
                {
                    c.Sprite = c.SpriteOld;
                    session.Transformed = false;
                    _sessions.SendToMap(c.Map, _packets.PlayerData(session));
                }

                _packets.Stats(session);
                _packets.Vital(session, Vital.Hp);
                _packets.Vital(session, Vital.Mp);
                PartyVitals?.Invoke(session);
            }

            // VB6 PotionLogic: a potion blocks another of its kind for two 1-second cycles.
            if (session.HpPot != 0 && ++session.HpCycle == 2)
            {
                session.HpPot = 0;
                session.HpCycle = 0;
            }

            if (session.MpPot != 0 && ++session.MpCycle == 2)
            {
                session.MpPot = 0;
                session.MpCycle = 0;
            }
        }

        if (_world.WorldBless)
        {
            if (_world.Bless1Seconds >= 1)
            {
                _world.Bless1Seconds--;
            }
            else
            {
                _world.WorldBless = false;
                _world.Bless1Seconds = 0;
                _packets.GlobalMsg(_pvp
                    ? "The World's Blessing 1 (+10% exp bonus) has come to an end!"
                    : "The World's Blessing 1 (+30% exp bonus) has come to an end!", ChatColor.Red);
            }
        }

        if (_world.WorldBless2)
        {
            if (_world.Bless2Seconds >= 1)
            {
                _world.Bless2Seconds--;
            }
            else
            {
                _world.WorldBless2 = false;
                _world.Bless2Seconds = 0;
                _packets.GlobalMsg("The World's Blessing 2 (+50% exp bonus) has come to an end!", ChatColor.Red);
            }
        }
    }

    /// <summary>Party vitals after a buff ends (set by the party service).</summary>
    public Action<ClientSession>? PartyVitals { get; set; }

    /// <summary>After a player gains a level in any stat (VB6 <c>SaveHighscore</c> in CheckPlayerLevelUp).</summary>
    public Action<ClientSession>? StatLevelledUp { get; set; }
}

public static class Grammar
{
    /// <summary>VB6 <c>CheckGrammar</c>: "a"/"an" before a word; a leading "$" means "no article".</summary>
    public static string WithArticle(string word, bool capital = false)
    {
        if (word.StartsWith('$'))
        {
            return word[1..];
        }

        var vowel = word.Length > 0 && "aeiou".Contains(char.ToLowerInvariant(word[0]));
        return (vowel ? (capital ? "An " : "an ") : (capital ? "A " : "a ")) + word;
    }
}
