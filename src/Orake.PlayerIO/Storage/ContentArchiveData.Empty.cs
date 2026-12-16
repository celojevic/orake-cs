namespace Orake.PlayerIO.Storage;

/// <summary>
/// Stands in for the packed game content until it is generated (see tools/Orake.PlayerIO.Generator): a room built
/// with it has no maps, items or NPCs.
/// </summary>
internal static class ContentArchiveData
{
    public static byte[] Bytes() => new byte[0];
}
