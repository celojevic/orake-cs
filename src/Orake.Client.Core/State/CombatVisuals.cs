using Orake.Common.Game;

namespace Orake.Client.Core.State;

/// <summary>
/// What the VB6 client kept for drawing combat: blood splats, animation instances and projectiles. The handlers fill
/// these; a renderer reads them, advances their timers and clears finished entries, as the VB6 render loop did.
/// </summary>
public sealed class CombatVisuals
{
    /// <summary>The size of the blood and animation rings (VB6 <c>MAX_BYTE</c>).</summary>
    public const int RingSize = 255;

    /// <summary>The number of blood sprites to pick from (VB6 <c>BloodCount</c>, the count of blood textures); set by the front end.</summary>
    public int BloodSpriteCount { get; set; } = 1;

    /// <summary>VB6 <c>Blood()</c>, 1-based; a ring reused from <see cref="BloodIndex"/>.</summary>
    public BloodSplat[] Blood { get; } = Ring<BloodSplat>();

    /// <summary>The last blood slot used (VB6 <c>BloodIndex</c>).</summary>
    public int BloodIndex { get; set; }

    /// <summary>VB6 <c>AnimInstance()</c>, 1-based; a ring reused from <see cref="AnimationIndex"/>.</summary>
    public AnimationInstance[] Animations { get; } = Ring<AnimationInstance>();

    /// <summary>The last animation slot used (VB6 <c>AnimationIndex</c>).</summary>
    public int AnimationIndex { get; set; }

    /// <summary>Flying projectiles (VB6 <c>ProjectileList</c>); the renderer removes those that arrive.</summary>
    public List<Projectile> Projectiles { get; } = new();

    /// <summary>The map changed: VB6 HandleCheckForMap cleared the blood.</summary>
    public void ClearBlood()
    {
        for (var i = 1; i <= RingSize; i++)
        {
            Blood[i] = new BloodSplat();
        }
    }

    /// <summary>VB6 MapDone cleared every animation instance (<c>ClearAnimInstance</c>).</summary>
    public void ClearAnimations()
    {
        for (var i = 1; i <= RingSize; i++)
        {
            Animations[i] = new AnimationInstance();
        }
    }

    private static T[] Ring<T>() where T : new() => ContentArrays.New<T>(RingSize);
}

/// <summary>VB6 <c>BloodRec</c>; X and Y are tiles.</summary>
public sealed class BloodSplat
{
    public int Sprite;
    public long Timer;
    public int X;
    public int Y;
}

/// <summary>VB6 <c>AnimInstanceRec</c>: an animation playing at a tile or locked to a player or NPC.</summary>
public sealed class AnimationInstance
{
    public int Animation;
    public int X;
    public int Y;

    /// <summary>What it follows: 0 = the tile, else a <see cref="TargetType"/>.</summary>
    public TargetType LockType;

    public int LockIndex;

    // Per layer (0 = below, 1 = above): timing, whether it still draws, and loop/frame counters.
    public readonly long[] Timer = new long[2];
    public readonly bool[] Used = new bool[2];
    public readonly int[] LoopIndex = new int[2];
    public readonly int[] FrameIndex = new int[2];
}

/// <summary>VB6 <c>ProjectileRec</c>; positions are pixels.</summary>
public sealed class Projectile
{
    public int X;
    public int Y;
    public int TargetX;
    public int TargetY;
    public int RotateSpeed;
    public float Rotate;
    public int Graphic;

    /// <summary>A Poison Wars arrow: it flies in <see cref="Dir"/> instead of at a target.</summary>
    public bool IsPoisonWars;

    public Direction Dir;
}
