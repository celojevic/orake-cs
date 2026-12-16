namespace Orake.GameServer;

/// <summary>One entry of the network-wide online list.</summary>
public sealed class NetworkPlayer
{
    public string LoginName { get; private set; } = string.Empty;
    public string CharacterName { get; private set; } = string.Empty;
    public byte ServerNum { get; private set; }

    /// <summary>VB6 marks empty entries with a single space.</summary>
    public bool IsEmpty => LoginName.Trim().Length == 0;

    public void Set(string login, string characterName, byte serverNum)
    {
        LoginName = login;
        CharacterName = characterName;
        ServerNum = serverNum;
    }

    public void Clear() => Set(string.Empty, string.Empty, 0);
}

/// <summary>A security-list update shared with the other servers (VB6 <c>mSendSecurityFile</c>).</summary>
public sealed class SecurityRelay(
    string ip, byte ipFlag,
    string mac, byte macFlag,
    string hdid, byte hdidFlag,
    string login, byte loginFlag,
    string name, byte captchaFlag, byte warnFlag)
{
    public string Ip { get; } = ip;
    public byte IpFlag { get; } = ipFlag;
    public string Mac { get; } = mac;
    public byte MacFlag { get; } = macFlag;
    public string Hdid { get; } = hdid;
    public byte HdidFlag { get; } = hdidFlag;
    public string Login { get; } = login;
    public byte LoginFlag { get; } = loginFlag;
    public string Name { get; } = name;
    public byte CaptchaFlag { get; } = captchaFlag;
    public byte WarnFlag { get; } = warnFlag;
}
