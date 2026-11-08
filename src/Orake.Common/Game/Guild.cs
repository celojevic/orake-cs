using static Orake.Common.Game.GameConstants;
using Orake.Common.Persistence;
using Orake.Common.Text;

namespace Orake.Common.Game;

/// <summary>VB6 <c>GuildRec</c>. <see cref="Visit"/> is the guild file layout.</summary>
public sealed class Guild : IVb6Record
{
    public bool InUse;
    public string Name = string.Empty;
    public string Tag = VbString.NewFixed(GuildTagLength);
    public int FileId;
    public readonly GuildMember[] Members = OneBased<GuildMember>(MaxGuildMembers);
    public readonly GuildRank[] Ranks = OneBased<GuildRank>(MaxGuildRanks);
    public string Welcome = VbString.NewFixed(GuildTextLength);
    public short RecruitRank;
    public short Color;

    public void Visit(IVb6Visitor v)
    {
        v.Boolean(ref InUse);
        v.String(ref Name);
        v.FixedString(ref Tag, GuildTagLength);
        v.Int32(ref FileId);
        v.Records(Members, 1, MaxGuildMembers);
        v.Records(Ranks, 1, MaxGuildRanks);
        v.FixedString(ref Welcome, GuildTextLength);
        v.Int16(ref RecruitRank);
        v.Int16(ref Color);
    }
}

public sealed class GuildMember : IVb6Record
{
    public bool Used;
    public string UserLogin = string.Empty;
    public string UserName = string.Empty;
    public bool Founder;
    public bool Online;
    public short Rank;
    public string Comment = VbString.NewFixed(GuildTextLength);

    public void Visit(IVb6Visitor v)
    {
        v.Boolean(ref Used);
        v.String(ref UserLogin);
        v.String(ref UserName);
        v.Boolean(ref Founder);
        v.Boolean(ref Online);
        v.Int16(ref Rank);
        v.FixedString(ref Comment, GuildTextLength);
    }
}

public sealed class GuildRank : IVb6Record
{
    public bool Used;
    public string Name = string.Empty;
    public readonly byte[] Permissions = new byte[MaxGuildRankPermissions + 1];

    public void Visit(IVb6Visitor v)
    {
        v.Boolean(ref Used);
        v.String(ref Name);
        v.Bytes(Permissions, 1, MaxGuildRankPermissions);
    }
}
