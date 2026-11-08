using Microsoft.Extensions.Logging;
using Orake.Common.Game;
using Orake.Common.Storage;
using Orake.GameServer.Features;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>The highscore table (VB6 SaveHighscore on level-ups and logout, LoadHighscore for the client's request).</summary>
public sealed class HighscoreService
{
    private const int ShownEntries = 7;

    private readonly ClientSessions _sessions;
    private readonly GamePackets _packets;
    private readonly IHighscoreStore _store;
    private readonly ILogger<HighscoreService> _logger;

    public HighscoreService(ClientSessions sessions, GamePackets packets, IHighscoreStore store, Progression progression, WorldFeature world, ILogger<HighscoreService> logger)
    {
        _sessions = sessions;
        _packets = packets;
        _store = store;
        _logger = logger;
        progression.StatLevelledUp += Save;
        world.PlayerLeaving += Save;
    }

    /// <summary>
    /// VB6 <c>SaveHighscore</c>: skipped below total level 10 unless the stat levels add up to 60, and for staff above
    /// moderator. "Total Stats" leaves out the Kills stat.
    /// </summary>
    public void Save(ClientSession session)
    {
        if (session.Character is not { } c)
        {
            return;
        }

        if (c.Level < 10 && c.Stats.Skip(1).Take(GameConstants.StatCount).Sum() < 60)
        {
            return;
        }

        if (session.Access > (byte)AccessLevel.Monitor)
        {
            return;
        }

        var values = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Combat Level"] = c.Level };
        var total = 0;
        for (var s = 1; s <= GameConstants.StatCount; s++)
        {
            values[((Stat)s).ToString()] = c.Stats[s];
            if ((Stat)s != Stat.Kills)
            {
                total += c.Stats[s];
            }
        }

        values["Total Stats"] = total;
        _ = SaveAsync(new HighscoreEntry(session.Name, values));
    }

    private async Task SaveAsync(HighscoreEntry entry)
    {
        try
        {
            await _store.SaveAsync(entry);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save the highscores of {Name}", entry.CharacterName);
        }
    }

    /// <summary>
    /// VB6 <c>LoadHighscore</c>: the best 7 by a column the client names. Like VB6 (where the database query failed),
    /// an unknown column or an empty table sends nothing.
    /// </summary>
    public async Task SendTopAsync(ClientSession session, string column)
    {
        IReadOnlyList<(string Name, int Value)>? top;
        try
        {
            top = await _store.TopAsync(column, ShownEntries);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load the {Column} highscores", column);
            return;
        }

        if (!_sessions.IsCurrent(session) || top is not { Count: > 0 })
        {
            return;
        }

        _packets.PlayerMsg(session, $"Top 7 {column} Highscores", ChatColor.Yellow);
        for (var i = 0; i < top.Count; i++)
        {
            _packets.PlayerMsg(session, $"{i + 1}. {top[i].Name}: {top[i].Value}", ChatColor.BrightGreen);
        }
    }
}

/// <summary>
/// VB6 <c>UpdateSavePlayers</c>: every 5 minutes, saves every logged-in account and its banks. (VB6 also saved the
/// market here; the market service does that.)
/// </summary>
public sealed class AutoSaveService : IGameTicker
{
    private const int IntervalMs = 300_000;

    private readonly ClientSessions _sessions;
    private readonly PlayerPersistence _persistence;
    private readonly ILogger<AutoSaveService> _logger;
    private long _nextSave = GameLoop.Now + IntervalMs;

    public AutoSaveService(ClientSessions sessions, PlayerPersistence persistence, ILogger<AutoSaveService> logger)
    {
        _sessions = sessions;
        _persistence = persistence;
        _logger = logger;
    }

    public void Tick(long now)
    {
        if (now < _nextSave)
        {
            return;
        }

        _nextSave = now + IntervalMs;
        SaveAll();
    }

    public void SaveAll()
    {
        var online = _sessions.All.Where(s => s.IsLoggedIn).ToList();
        if (online.Count == 0)
        {
            return;
        }

        _logger.LogInformation("Saving all online players...");
        foreach (var session in online)
        {
            _persistence.SaveAccount(session);
            _persistence.SaveBanks(session);
        }
    }
}
