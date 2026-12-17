namespace Orake.GameServer.World;

/// <summary>
/// Character names that are being taken right now: checked against the list of names, but not in it yet. Other
/// connections' packets are handled while one waits for the list, so whoever takes a name (a new character, a
/// rename) holds it from before the check until it is in the list; two at the same moment can't both get it.
/// Used on the game loop only.
/// </summary>
public sealed class CharacterNameHolds
{
    private readonly HashSet<string> _held = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Holds the name (spaces around it don't count) unless someone else holds it.</summary>
    public bool TryHold(string name) => _held.Add(name.Trim());

    public void Release(string name) => _held.Remove(name.Trim());
}
