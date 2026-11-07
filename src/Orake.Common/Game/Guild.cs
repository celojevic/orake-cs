using static Orake.Common.Game.GameConstants;
using Orake.Common.Text;

namespace Orake.Common.Game;

/// <summary>VB6 <c>GuildRec</c>.</summary>
public sealed class Guild
{
    public bool InUse { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Tag { get; set; } = VbString.NewFixed(GuildTagLength);
    public int FileId { get; set; }
    public GuildMember[] Members { get; } = OneBased<GuildMember>(MaxGuildMembers);
    public GuildRank[] Ranks { get; } = OneBased<GuildRank>(MaxGuildRanks);
    public string Welcome { get; set; } = VbString.NewFixed(GuildTextLength);
    public short RecruitRank { get; set; }
    public short Color { get; set; }
}

public sealed class GuildMember
{
    public bool Used { get; set; }
    public string UserLogin { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public bool Founder { get; set; }
    public bool Online { get; set; }
    public short Rank { get; set; }
    public string Comment { get; set; } = VbString.NewFixed(GuildTextLength);
}

public sealed class GuildRank
{
    public bool Used { get; set; }
    public string Name { get; set; } = string.Empty;
    public byte[] Permissions { get; } = new byte[MaxGuildRankPermissions + 1];
}
