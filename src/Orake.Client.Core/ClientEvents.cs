using Orake.Common.Protocol;

namespace Orake.Client.Core;

/// <summary>
/// What the VB6 handlers did to the UI (show a form, play a sound, pop a message box), raised as events so any front
/// end can react. Events are raised from <see cref="GameClient.ProcessIncoming"/>, on the caller's thread.
/// </summary>
public sealed class ClientEvents
{
    /// <summary>A message box from the server (AlertMsg). VB6 also returned to the login screen.</summary>
    public event Action<string>? Alert;

    /// <summary>The connection closed.</summary>
    public event Action? Disconnected;

    /// <summary>The character list arrived; show the character screen.</summary>
    public event Action? CharacterScreen;

    /// <summary>The class list for a new character arrived; show the character creation screen.</summary>
    public event Action? NewCharacterScreen;

    /// <summary>Login accepted; game data is on its way (VB6 status "Receiving game data...").</summary>
    public event Action? LoggedIn;

    /// <summary>The world starts (InGame): front ends start their game loop here.</summary>
    public event Action? EnteredGame;

    /// <summary>A map finished loading (MapDone).</summary>
    public event Action? MapLoaded;

    /// <summary>Play this music file, or stop the music when null (MapDone).</summary>
    public event Action<string?>? MapMusic;

    /// <summary>Once a second while in game, after <see cref="GameClient.Update"/> ran the VB6 one-second timers (front ends hang their own, e.g. stamina, here).</summary>
    public event Action? SecondElapsed;

    /// <summary>After each handled packet, for diagnostics and tests.</summary>
    public event Action<ServerPacket>? PacketHandled;

    internal void RaiseAlert(string message) => Alert?.Invoke(message);

    internal void RaiseDisconnected() => Disconnected?.Invoke();

    internal void RaiseCharacterScreen() => CharacterScreen?.Invoke();

    internal void RaiseNewCharacterScreen() => NewCharacterScreen?.Invoke();

    internal void RaiseLoggedIn() => LoggedIn?.Invoke();

    internal void RaiseEnteredGame() => EnteredGame?.Invoke();

    internal void RaiseMapLoaded() => MapLoaded?.Invoke();

    internal void RaiseMapMusic(string? file) => MapMusic?.Invoke(file);

    internal void RaiseSecondElapsed() => SecondElapsed?.Invoke();

    internal void RaisePacketHandled(ServerPacket packet) => PacketHandled?.Invoke(packet);
}
