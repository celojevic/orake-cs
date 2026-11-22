using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using static Orake.Common.Game.GameConstants;

namespace Orake.Client.Core.Features;

/// <summary>
/// Vitals, stats and experience, attacking, targeting, buffs, stuns, death, blood and projectiles, the special bar and
/// the class change.
/// </summary>
public sealed class CombatFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>A client-side refusal VB6 showed with <c>CreateBattleMsg</c>/<c>AddText</c> (e.g. "You are not currently transformed.").</summary>
    public event Action<string>? Notice;

    /// <summary>A player (or their pet when the flag is set) swung (Attack): play the attack animation.</summary>
    public event Action<int, bool>? PlayerAttacked;

    /// <summary>Blood was added at a tile (Blood).</summary>
    public event Action<BloodSplat>? BloodAdded;

    /// <summary>A projectile was launched (CreateProjectile).</summary>
    public event Action<Projectile>? ProjectileCreated;

    /// <summary>Show the class change window (NewClass); the choices are in <see cref="CombatState.NewClassChoices"/>.</summary>
    public event Action? NewClassOffered;

    /// <summary>Ask "Are you sure?" before turning the item into gold (AlchyQuestion); answer with <see cref="SendAcceptAlchy"/>.</summary>
    public event Action? AlchemyQuestion;

    private CombatState Combat => State.Combat;

    public override void Register()
    {
        Client.World.MapChanging += State.Visuals.ClearBlood;
        Events.MapLoaded += State.Visuals.ClearAnimations;

        Handle(ServerPacket.PlayerHp, r => HandleVital(r, Vital.Hp));
        Handle(ServerPacket.PlayerMp, r => HandleVital(r, Vital.Mp));
        Handle(ServerPacket.PlayerStats, HandlePlayerStats);
        Handle(ServerPacket.PlayerEXP, HandlePlayerExp);
        Handle(ServerPacket.Attack, HandleAttack);
        Handle(ServerPacket.Target, HandleTarget);
        Handle(ServerPacket.Stunned, r => Combat.StunDuration = r.ReadInt32());
        Handle(ServerPacket.ApplyBuff, HandleApplyBuff);
        Handle(ServerPacket.PlayerDead, HandlePlayerDead);
        Handle(ServerPacket.SpecBar, HandleSpecBar);
        Handle(ServerPacket.Blood, HandleBlood);
        Handle(ServerPacket.CreateProjectile, HandleCreateProjectile);
        Handle(ServerPacket.NewClass, HandleNewClass);
        Handle(ServerPacket.AlchyQuestion, _ => AlchemyQuestion?.Invoke());
    }

    // ---- Senders ----

    /// <summary>VB6 <c>CAttack</c> (built inline in <c>CheckAttack</c>): attack whatever we face; <paramref name="spec"/> uses the special bar.</summary>
    public void SendAttack(bool spec = false)
    {
        var p = Packet(ClientPacket.Attack, 8);
        p.WriteByte(spec ? (byte)1 : (byte)0);
        Send(p);
    }

    /// <summary>
    /// The network half of VB6 <c>CheckAttack</c>: attacks unless a spell is being cast or the last swing was less than
    /// <paramref name="attackSpeed"/> ms ago (the weapon's speed, 1000 unarmed), then starts our attack animation.
    /// Range, target and slayer checks belong to the front end's input code; the server checks them all again.
    /// Returns whether the attack was sent.
    /// </summary>
    /// <remarks>
    /// VB6 also waited for <c>Attacking</c> to be cleared by its render loop; here only the timer gates the next swing.
    /// </remarks>
    public bool Attack(int attackSpeed = 1000, bool spec = false)
    {
        if (State.Me is null || Combat.SpellBuffer > 0 || Combat.Players[State.MyIndex].InDeath)
        {
            return false;
        }

        var me = Combat.Players[State.MyIndex];
        var now = Environment.TickCount64;
        if (me.AttackTimer != 0 && me.AttackTimer + attackSpeed >= now)
        {
            return false;
        }

        me.Attacking = true;
        me.AttackTimer = now;
        SendAttack(spec);
        return true;
    }

    /// <summary>VB6 <c>SendTarget</c>: target a player by slot.</summary>
    public void SendTarget(int playerIndex)
    {
        var p = Packet(ClientPacket.Target, 8);
        p.WriteInt32(playerIndex);
        Send(p);
    }

    /// <summary>
    /// VB6 <c>PlayerSearch</c>: a click on a tile; the server targets the player or NPC there. The sizes are the clicked
    /// NPC sprite's frame size in pixels (0 for normal 32x32 sprites), which VB6 took from the loaded textures.
    /// </summary>
    public void SendSearch(int x, int y, int spriteHeight = 0, int spriteWidth = 0)
    {
        var p = Packet(ClientPacket.Search, 20);
        p.WriteInt32(x);
        p.WriteInt32(y);
        p.WriteInt32(Math.Max(spriteHeight, 0));
        p.WriteInt32(Math.Max(spriteWidth, 0));
        Send(p);
    }

    /// <summary>VB6 <c>SendTargetRequest</c>: 1 = player, 2 = NPC, then the target. (The server ignores it, as VB6 did.)</summary>
    public void SendTargetRequest()
    {
        var p = Packet(ClientPacket.SendTargetRequest, 12);
        if (Combat.TargetType == TargetType.Player)
        {
            p.WriteInt32(1);
        }
        else if (Combat.TargetType == TargetType.Npc)
        {
            p.WriteInt32(2);
        }

        p.WriteInt32(Combat.Target);
        Send(p);
    }

    /// <summary>VB6 <c>SendCancelBuff</c>: right-click a buff to end it.</summary>
    public void SendCancelBuff(int slot)
    {
        if (slot is < 1 or > MaxBuffs)
        {
            return;
        }

        var p = Packet(ClientPacket.CancelBuff, 8);
        p.WriteByte((byte)slot);
        Send(p);
    }

    /// <summary>VB6 <c>SendCancelTransform</c>.</summary>
    public void SendCancelTransform()
    {
        if (State.Me is not { Transformed: 1 })
        {
            Notice?.Invoke("You are not currently transformed.");
            return;
        }

        Send(Packet(ClientPacket.CancelTransform, 4));
    }

    /// <summary>VB6 <c>SendAcceptAlchy</c>: "yes" to the AlchyQuestion dialogue.</summary>
    public void SendAcceptAlchy() => Send(Packet(ClientPacket.AcceptAlchy, 4));

    /// <summary>VB6 <c>SendNewClass</c>: picks a class from the class change window, which closes and lets us move again.</summary>
    public void SendNewClass(int classNumber)
    {
        var p = Packet(ClientPacket.NewClass, 8);
        p.WriteByte((byte)classNumber);
        Send(p);
        State.CanMove = true;
    }

    // ---- Handlers ----

    private void HandleVital(PacketReader r, Vital vital)
    {
        var index = r.ReadInt32();
        if (index is < 1 or > MaxPlayers)
        {
            return;
        }

        var player = Combat.Players[index];
        player.MaxVitals[(int)vital] = r.ReadInt32();

        // VB6 SetPlayerVital caps the value at the maximum.
        player.Vitals[(int)vital] = Math.Min(r.ReadInt32(), player.MaxVitals[(int)vital]);
    }

    private void HandlePlayerStats(PacketReader r)
    {
        var me = State.Me;
        for (var s = 1; s <= StatCount; s++)
        {
            var equipment = r.ReadInt32();
            var stat = r.ReadInt32();
            if (me is not null)
            {
                me.EquipmentStats[s] = equipment;
                me.Stats[s] = stat;
            }
        }

        var info = Combat.Info;
        info.AttackDamage = r.ReadInt32();
        info.ArcheryDamage = r.ReadInt32();
        info.PDef = r.ReadInt32();
        info.MDef = r.ReadInt32();
        info.RDef = r.ReadInt32();
        info.Block = r.ReadInt32();
        info.Crit = r.ReadInt32();
        info.Dodge = r.ReadInt32();
        info.Parry = r.ReadInt32();
    }

    private void HandlePlayerExp(PacketReader r)
    {
        for (var s = 1; s <= StatCount; s++)
        {
            Combat.StatExp[s] = r.ReadInt32();
            Combat.StatToNextLevel[s] = r.ReadInt32();
        }
    }

    /// <summary>
    /// VB6 HandleAttack. VB6 also set <c>lastAttack</c> from the attacker's weapon (projectile weapons show longer);
    /// that's drawing timing a renderer derives from the weapon itself.
    /// </summary>
    private void HandleAttack(PacketReader r)
    {
        var index = r.ReadInt32();
        if (index is < 1 or > MaxPlayers)
        {
            return;
        }

        var isPet = r.ReadInt32() == 1;
        var player = Combat.Players[index];
        if (isPet)
        {
            player.PetAttacking = true;
            player.PetAttackTimer = Environment.TickCount64;
        }
        else
        {
            player.Attacking = true;
            player.AttackTimer = Environment.TickCount64;
        }

        PlayerAttacked?.Invoke(index, isPet);
    }

    private void HandleTarget(PacketReader r)
    {
        Combat.Target = r.ReadInt32();
        Combat.TargetType = (TargetType)r.ReadInt32();
    }

    private void HandleApplyBuff(PacketReader r)
    {
        var slot = r.ReadInt32();
        if (slot is < 1 or > MaxBuffs)
        {
            return;
        }

        var buff = Combat.Buffs[slot];
        buff.Type = (BuffType)r.ReadInt32();
        buff.Timer = r.ReadInt32();
        buff.Value = r.ReadInt32();
        buff.ItemNum = r.ReadInt32();
        buff.SpellNum = r.ReadInt32();
    }

    private void HandlePlayerDead(PacketReader r)
    {
        var index = r.ReadInt32();
        if (index is < 1 or > MaxPlayers)
        {
            return;
        }

        Combat.Players[index].InDeath = r.ReadByte() == 1;
    }

    private void HandleSpecBar(PacketReader r)
    {
        var spec = r.ReadByte();
        if (State.Me is { } me)
        {
            me.Spec = spec;
        }

        Combat.InSpec = r.ReadByte();
    }

    /// <summary>
    /// VB6 HandleBlood: one splat per tile, with a random sprite, in a ring of slots. VB6 compared against every slot,
    /// so empty slots (at 0, 0) kept tile (0, 0) from ever bleeding; only used slots are compared here.
    /// </summary>
    private void HandleBlood(PacketReader r)
    {
        var x = r.ReadInt32();
        var y = r.ReadInt32();
        var visuals = State.Visuals;
        for (var i = 1; i <= CombatVisuals.RingSize; i++)
        {
            if (visuals.Blood[i].Sprite > 0 && visuals.Blood[i].X == x && visuals.Blood[i].Y == y)
            {
                return;
            }
        }

        visuals.BloodIndex++;
        if (visuals.BloodIndex >= CombatVisuals.RingSize)
        {
            visuals.BloodIndex = 1;
        }

        var blood = visuals.Blood[visuals.BloodIndex] = new BloodSplat
        {
            X = x,
            Y = y,
            Sprite = Random.Shared.Next(1, Math.Max(visuals.BloodSpriteCount, 1) + 1),
            Timer = Environment.TickCount64,
        };
        BloodAdded?.Invoke(blood);
    }

    /// <summary>
    /// VB6 HandleCreateProjectile and <c>CreateProjectile</c>: the projectile flies from the attacker's tile to the
    /// target's (pixels). VB6 claimed a slot before validating the indexes; invalid projectiles are dropped here.
    /// </summary>
    private void HandleCreateProjectile(PacketReader r)
    {
        var attacker = r.ReadInt32();
        var attackerType = (TargetType)r.ReadInt32();
        var target = r.ReadInt32();
        var targetType = (TargetType)r.ReadInt32();
        var graphic = r.ReadInt32();
        var rotate = r.ReadInt32();
        var rotateSpeed = r.ReadInt32();
        var isPoisonWars = r.ReadInt32() == 1;
        var dir = (Direction)r.ReadInt32();
        if (r.HasFailed)
        {
            return;
        }

        if (!isPoisonWars && (attacker == 0 || target == 0))
        {
            return;
        }

        var projectile = new Projectile
        {
            Rotate = rotate,
            Graphic = graphic,
            RotateSpeed = (byte)rotateSpeed,
            IsPoisonWars = isPoisonWars,
            Dir = dir,
        };

        if (isPoisonWars)
        {
            if (PlayerAt(attacker) is not { } shooter)
            {
                return;
            }

            projectile.X = shooter.X * WorldFeature.TileSize;
            projectile.Y = shooter.Y * WorldFeature.TileSize;
        }
        else
        {
            if (TilePosition(attacker, attackerType) is not { } from || TilePosition(target, targetType) is not { } to)
            {
                return;
            }

            projectile.X = from.X * WorldFeature.TileSize;
            projectile.Y = from.Y * WorldFeature.TileSize;
            projectile.TargetX = to.X * WorldFeature.TileSize;
            projectile.TargetY = to.Y * WorldFeature.TileSize;
        }

        State.Visuals.Projectiles.Add(projectile);
        ProjectileCreated?.Invoke(projectile);
    }

    private (int X, int Y)? TilePosition(int index, TargetType type) => type switch
    {
        TargetType.Player when PlayerAt(index) is { } p => (p.X, p.Y),
        TargetType.Npc when State.MapNpcs.At(index) is { } n => (n.X, n.Y),
        _ => null,
    };

    /// <summary>VB6 HandleNewClass: each base class (1-4) offers three advanced classes.</summary>
    private void HandleNewClass(PacketReader r)
    {
        var baseClass = r.ReadByte();
        if (baseClass is >= 1 and <= 4)
        {
            var first = 5 + ((baseClass - 1) * 3);
            for (var i = 1; i <= 3; i++)
            {
                Combat.NewClassChoices[i] = first + i - 1;
            }
        }

        State.CanMove = false;
        NewClassOffered?.Invoke();
    }
}
