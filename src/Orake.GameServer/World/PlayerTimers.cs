using Orake.Common.Game;
using Orake.Common.Protocol;
using Orake.GameServer.Content;
using Orake.GameServer.Networking;

namespace Orake.GameServer.World;

/// <summary>
/// Per-player combat timers (VB6 tmr25 block and <c>UpdatePlayerVitals</c>): respawning after death, stuns, the
/// pause in regeneration after a hit, rage attack sequences, and HP/MP regeneration every 5 seconds.
/// </summary>
public sealed class PlayerTimers : IGameTicker
{
    private const int FastInterval = 25;
    private const int VitalsInterval = 5000;
    private const int RegenDelayAfterHit = 5000;
    private const int SingleAttackerTimeout = 7000;

    private readonly ClientSessions _sessions;
    private readonly GameContent _content;
    private readonly GamePackets _packets;
    private readonly PlayerStats _stats;
    private readonly Progression _progression;
    private readonly Combat _combat;
    private long _nextFast;
    private long _nextVitals;

    public PlayerTimers(ClientSessions sessions, GameContent content, GamePackets packets, PlayerStats stats, Progression progression, Combat combat)
    {
        _sessions = sessions;
        _content = content;
        _packets = packets;
        _stats = stats;
        _progression = progression;
        _combat = combat;
    }

    public void Tick(long now)
    {
        if (now >= _nextFast)
        {
            _nextFast = now + FastInterval;
            foreach (var session in _sessions.Playing.ToList())
            {
                if (_sessions.IsCurrent(session) && session.Character is not null)
                {
                    FastTick(session, now);
                }
            }
        }

        if (now >= _nextVitals)
        {
            _nextVitals = now + VitalsInterval;
            foreach (var session in _sessions.Playing.ToList())
            {
                RegenerateVitals(session);
            }
        }
    }

    private void FastTick(ClientSession session, long now)
    {
        if (session.SingleAttacker > 0 && session.SingleAttackerTimer + SingleAttackerTimeout < now)
        {
            session.SingleAttacker = 0;
            session.SingleAttackerTimer = 0;
        }


        if (session.InDeath && session.DeathTimer <= now)
        {
            _combat.Respawn(session);
        }

        if (session.StunDuration > 0 && now > session.StunTimer + (session.StunDuration * 1000L))
        {
            session.StunDuration = 0;
            session.StunTimer = 0;
            var stunned = ClientSessions.Packet(ServerPacket.Stunned, 8);
            stunned.WriteInt32(0);
            ClientSessions.SendTo(session, stunned);
        }

        if (session.StopRegen && session.StopRegenTimer + RegenDelayAfterHit < now)
        {
            session.StopRegen = false;
            session.StopRegenTimer = 0;
        }

        ContinueRage(session, now);
    }

    /// <summary>A rage attack hits several times, <c>SpecSpeed</c> ms apart, up to the weapon's hit count.</summary>
    private void ContinueRage(ClientSession session, long now)
    {
        var weaponNum = session.Character!.Equipment[(int)EquipmentSlot.Weapon];
        if (session.InSpec != 1 || weaponNum <= 0 || now <= session.SpecTimer)
        {
            return;
        }

        var weapon = _content.Items[weaponNum];
        if (session.CurrentSpec > weapon.HitsAmount)
        {
            session.InSpec = 0;
            session.CurrentSpec = 0;
            session.SpecTimer = 0;
            _packets.SpecBar(session);
            return;
        }

        _combat.PlayerAttackAnimation(session);
        if (session.Target > 0 && weapon.Projectile > 0)
        {
            switch (session.TargetType)
            {
                case TargetType.Npc:
                    _combat.TryPlayerShootNpc(session, session.Target, spec: true);
                    break;
                case TargetType.Player when _sessions[session.Target] is { } victim:
                    _combat.TryPlayerShootPlayer(session, victim, spec: true);
                    break;
            }
        }
        else
        {
            foreach (var other in _sessions.All.Where(o => o != session && o.Character is not null).ToList())
            {
                _combat.TryPlayerAttackPlayer(session, other, spec: true);
            }

            for (var slot = 1; slot <= GameConstants.MaxMapNpcs && session.Character is not null; slot++)
            {
                _combat.TryPlayerAttackNpc(session, slot, spec: true);
            }
        }

        session.SpecTimer = now + weapon.SpecSpeed;
        session.CurrentSpec++;
    }

    /// <summary>VB6 <c>UpdatePlayerVitals</c>: a tenth of the maximum (at least 2) unless dead or recently hit.</summary>
    private void RegenerateVitals(ClientSession session)
    {
        if (session.StopRegen || session.InDeath || session.Character is not { } c)
        {
            return;
        }

        foreach (var vital in (Vital[])[Vital.Hp, Vital.Mp])
        {
            var max = _stats.MaxVital(session, vital);
            if (c.Vitals[(int)vital] != max)
            {
                _progression.SetVital(session, vital, c.Vitals[(int)vital] + Math.Max(PlayerStats.CLng(max / 10.0), 2));
                _packets.Vital(session, vital);
                _combat.PartyVitals?.Invoke(session);
            }
        }
    }
}
