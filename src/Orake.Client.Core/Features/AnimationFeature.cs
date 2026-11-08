using Orake.Client.Core.State;
using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;

namespace Orake.Client.Core.Features;

/// <summary>Animation definitions and the animations playing on the map (spell effects, hits).</summary>
public sealed class AnimationFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>An animation started (Animation); VB6 also played its sound here (<c>PlayMapSound</c>).</summary>
    public event Action<AnimationInstance>? AnimationStarted;

    public override void Register()
    {
        ContentRecords.LoadCached(Client, DataRevision.Animation, State.Animations);

        Handle(ServerPacket.UpdateAnimation, r => ContentRecords.Read(Client, r, DataRevision.Animation, State.Animations));
        Handle(ServerPacket.Animation, HandleAnimation);
    }

    /// <summary>VB6 HandleAnimation: the next slot of the instance ring.</summary>
    private void HandleAnimation(PacketReader r)
    {
        var visuals = State.Visuals;
        visuals.AnimationIndex++;
        if (visuals.AnimationIndex >= CombatVisuals.RingSize)
        {
            visuals.AnimationIndex = 1;
        }

        var instance = new AnimationInstance
        {
            Animation = r.ReadInt32(),
            X = r.ReadInt32(),
            Y = r.ReadInt32(),
            LockType = (TargetType)r.ReadByte(),
            LockIndex = r.ReadInt32(),
        };
        instance.Used[0] = true;
        instance.Used[1] = true;
        visuals.Animations[visuals.AnimationIndex] = instance;
        AnimationStarted?.Invoke(instance);
    }
}
