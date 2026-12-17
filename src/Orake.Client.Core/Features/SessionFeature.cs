using Orake.Common.Game;
using Orake.Common.Networking;
using Orake.Common.Protocol;
using Orake.Common.Text;

namespace Orake.Client.Core.Features;

/// <summary>
/// The rest of the session: ping, the game clock, music and sounds, screen effects, news, videos, the captcha, the
/// logout delay, and account settings (password, e-mail, name, bug reports).
/// </summary>
public sealed class SessionFeature(GameClient client) : ClientFeature(client)
{
    /// <summary>VB6 <c>SpecialEffect</c> types (<c>EFFECT_TYPE_*</c>).</summary>
    public const int EffectFadeIn = 1, EffectFadeOut = 2, EffectFlash = 3, EffectFog = 4, EffectWeather = 5, EffectTint = 6;

    /// <summary>How many seconds the captcha gives per attempt, and how many attempts (VB6 <c>frmcaptcha</c>).</summary>
    public const int CaptchaSeconds = 60, CaptchaAttempts = 3;

    private const string CaptchaCharacters = "abcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>Stop the music, then play this file (VB6 <c>HandlePlayBGM</c>: <c>StopMusic</c>, <c>PlayMusic</c> if music is on).</summary>
    public event Action<string>? PlayMusic;

    /// <summary>Stop the music (VB6 <c>StopMusic</c>; also FadeoutBGM, which VB6 never faded).</summary>
    public event Action? StopMusic;

    /// <summary>Play a sound file (VB6 <c>PlaySound</c>).</summary>
    public event Action<string>? PlaySound;

    /// <summary>Stop every playing sound (VB6 <c>HandleStopSound</c>).</summary>
    public event Action? StopSounds;

    /// <summary>
    /// The sound of a thing at a tile (VB6 <c>PlayMapSound</c>): the front end looks up the sound of entity
    /// <see cref="MapSound.EntityNum"/> (1 animation, 2 item, 3 NPC, 4 resource, 5 spell) and plays it.
    /// </summary>
    public event Action<MapSound>? MapSoundPlayed;

    /// <summary>A hit flash on an NPC (true) or player (false) slot (VB6 <c>StartFlash</c>).</summary>
    public event Action<int, bool>? Flashed;

    /// <summary>A screen effect started (one of the <c>Effect*</c> constants); state is already updated.</summary>
    public event Action<int>? SpecialEffect;

    /// <summary>The news arrived; show the news window (VB6 <c>GUI_NEWS</c>).</summary>
    public event Action<string>? NewsShown;

    /// <summary>Play this video, a file name in the client's videos folder (VB6 <c>PlayVideo</c>).</summary>
    public event Action<string>? PlayVideo;

    /// <summary>A name change item was used; ask for the new name and answer with <see cref="SendChangeName"/>.</summary>
    public event Action? ChangeNameRequested;

    /// <summary>A captcha must be solved (VB6 <c>frmcaptcha</c>); the code to show is in <c>State.Session.CaptchaCode</c>.</summary>
    public event Action? CaptchaShown;

    /// <summary>The captcha was solved and can be closed.</summary>
    public event Action? CaptchaSolved;

    /// <summary>The captcha failed three times; VB6 logged out. <see cref="Logout"/> has already been called.</summary>
    public event Action? CaptchaFailed;

    /// <summary>The map name asked for with <see cref="SendGetMapName"/> arrived (VB6 <c>TrackString</c>).</summary>
    public event Action<string>? MapNameReceived;

    /// <summary>A ping answer arrived; the round trip in milliseconds.</summary>
    public event Action<long>? PingMeasured;

    public override void Register()
    {
        Handle(ServerPacket.SendPing, HandleSendPing);
        Handle(ServerPacket.ClientTime, HandleClientTime);
        Handle(ServerPacket.Flash, HandleFlash);
        Handle(ServerPacket.SpecialEffect, HandleSpecialEffect);
        Handle(ServerPacket.Sound, HandleSound);
        Handle(ServerPacket.PlayBGM, r =>
        {
            var file = r.ReadString();
            StopMusic?.Invoke();
            PlayMusic?.Invoke(file);
        });
        Handle(ServerPacket.PlaySound, r => PlaySound?.Invoke(r.ReadString()));
        Handle(ServerPacket.FadeoutBGM, _ => StopMusic?.Invoke());
        Handle(ServerPacket.StopSound, _ => StopSounds?.Invoke());
        Handle(ServerPacket.SendNews, r =>
        {
            State.Session.News = r.ReadString();
            NewsShown?.Invoke(State.Session.News);
        });
        Handle(ServerPacket.PlayVideo, r => PlayVideo?.Invoke(VbString.Trim(r.ReadString())));
        Handle(ServerPacket.Delay, _ => State.Session.LogOutTime = 10);
        Handle(ServerPacket.MapName, r =>
        {
            State.Session.TrackString = VbString.Trim(r.ReadString());
            MapNameReceived?.Invoke(State.Session.TrackString);
        });
        Handle(ServerPacket.AskChangeName, _ => ChangeNameRequested?.Invoke());
        Handle(ServerPacket.CCC, _ => ShowCaptcha());
        Handle(ServerPacket.WorldBless, r =>
        {
            State.WorldBlessTimer1 = r.ReadInt32();
            State.WorldBlessTimer2 = r.ReadInt32();
        });
        Handle(ServerPacket.PlayerLogOutTimer, HandlePlayerLogOutTimer);
    }

    // ---- Senders ----

    /// <summary>Measures the round trip (VB6 <c>GetPing</c>); the answer sets <c>State.Session.Ping</c>.</summary>
    public void SendCheckPing()
    {
        State.Session.PingStart = Environment.TickCount64;
        var p = Packet(ClientPacket.CheckPing, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>We chose to log out (<see cref="Logout"/>); the connection closes right after.</summary>
    public event Action? LoggedOut;

    /// <summary>
    /// VB6 <c>logoutGame</c>: refused while the ten second combat timer runs; otherwise tells the server (Quit) and
    /// closes the connection. Returns whether we logged out.
    /// </summary>
    public bool Logout()
    {
        if (State.InGame && State.Me is { TenSecondLogoutTimer: > 0 } me)
        {
            Client.Chat.AddText($"You cannot Logout for {me.TenSecondLogoutTimer} Second(s) !", ChatColor.BrightRed);
            return false;
        }

        State.InGame = false;
        SendQuit();
        LoggedOut?.Invoke();
        Client.Disconnect();
        return true;
    }

    /// <summary>VB6 <c>CQuit</c> on its own (normally sent by <see cref="Logout"/>).</summary>
    public void SendQuit()
    {
        var p = Packet(ClientPacket.Quit, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>VB6 <c>SendWhosOnline</c> (/who).</summary>
    public void SendWhosOnline() => Send(Packet(ClientPacket.WhosOnline, 4));

    /// <summary>VB6 /stats (the server ignores it, as VB6 did).</summary>
    public void SendGetStats()
    {
        var p = Packet(ClientPacket.GetStats, 8);
        p.WriteByte(1);
        Send(p);
    }

    /// <summary>VB6 <c>SendChangePassword</c>: the new password goes first.</summary>
    public void SendChangePassword(string newPassword, string oldPassword) =>
        SendTwoStrings(ClientPacket.ChangePass, newPassword, oldPassword);

    /// <summary>VB6 <c>SendChangeEmail</c>.</summary>
    public void SendChangeEmail(string email, string password) => SendTwoStrings(ClientPacket.ChangeEmail, email, password);

    /// <summary>VB6 <c>SendChangeName</c>: the answer to <see cref="ChangeNameRequested"/>.</summary>
    public void SendChangeName(string name) => SendString(ClientPacket.ChangeName, name);

    /// <summary>VB6 <c>SendBugReport</c>: nothing is sent for an empty report.</summary>
    public void SendBugReport(string report, bool isSuggestion, string subject)
    {
        if (report.Length == 0)
        {
            return;
        }

        var p = Packet(ClientPacket.BugReport, report.Length + subject.Length + 16);
        p.WriteString(report);
        p.WriteByte(isSuggestion ? (byte)1 : (byte)0);
        p.WriteString(subject);
        Send(p);
    }

    /// <summary>VB6 <c>SendGetHighscore</c>: the stat to rank by; the answer comes as chat.</summary>
    public void SendGetHighscore(string statName) => SendString(ClientPacket.GetHighscore, statName);

    /// <summary>VB6 <c>SendGetMapName</c>: the answer raises <see cref="MapNameReceived"/>.</summary>
    public void SendGetMapName(int map)
    {
        var p = Packet(ClientPacket.GetMapName, 8);
        p.WriteInt32(map);
        Send(p);
    }

    /// <summary>Redeems a code (VB6 <c>modCode.SendCode</c>, /code).</summary>
    public void SendCode(string code) => SendString(ClientPacket.SendCode, code);

    private void SendString(ClientPacket id, string text)
    {
        var p = Packet(id, text.Length + 8);
        p.WriteString(text);
        Send(p);
    }

    private void SendTwoStrings(ClientPacket id, string first, string second)
    {
        var p = Packet(id, first.Length + second.Length + 12);
        p.WriteString(first);
        p.WriteString(second);
        Send(p);
    }

    // ---- Captcha (VB6 frmCaptcha; the client checks the answer itself, nothing is sent) ----

    /// <summary>
    /// Checks a captcha answer (VB6 <c>Command4_Click</c>). A wrong answer counts as a failed attempt and shows a
    /// new code; the third failure logs out.
    /// </summary>
    public bool SubmitCaptcha(string answer)
    {
        var session = State.Session;
        if (!session.InCaptcha)
        {
            return false;
        }

        if (answer == session.CaptchaCode)
        {
            session.InCaptcha = false;
            CaptchaSolved?.Invoke();
            return true;
        }

        FailCaptchaAttempt();
        return false;
    }

    /// <summary>
    /// The once-a-second part of the VB6 game loop that belongs to the session: the game clock moves on by
    /// <c>GameSecondsPerSecond</c> (wrapping minutes and hours), the capture the flag round and the world blessings count
    /// down, and the captcha countdown runs. Called by <see cref="GameClient.Update"/>.
    /// </summary>
    public void AdvanceSecond()
    {
        var session = State.Session;
        session.GameSeconds += session.GameSecondsPerSecond;
        if (session.CtfTime > 0)
        {
            session.CtfTime--;
        }

        if (session.GameSeconds > 59)
        {
            // VB6 reset the seconds to 0 and added its constant GameMinutesPerMinute (1).
            session.GameSeconds = 0;
            session.GameMinutes++;
            if (session.GameMinutes > 59)
            {
                session.GameMinutes = 0;
                session.GameHours = (session.GameHours + 1) % 24;
            }
        }

        if (State.WorldBlessTimer1 > 0)
        {
            State.WorldBlessTimer1--;
        }

        if (State.WorldBlessTimer2 > 0)
        {
            State.WorldBlessTimer2--;
        }

        TickCaptcha();
    }

    /// <summary>Counts the captcha down by one second (VB6 <c>check_captcha_time</c>); the front end calls it every second.</summary>
    public void TickCaptcha()
    {
        var session = State.Session;
        if (!session.InCaptcha)
        {
            return;
        }

        if (session.CaptchaCountdown >= 1)
        {
            session.CaptchaCountdown--;
            return;
        }

        FailCaptchaAttempt();
    }

    /// <summary>Shows a new code and restarts the countdown (VB6 <c>btnredo_Click</c>).</summary>
    public void NewCaptchaCode()
    {
        State.Session.CaptchaCountdown = CaptchaSeconds;
        State.Session.CaptchaCode = RandomCaptchaCode();
    }

    private void ShowCaptcha()
    {
        var session = State.Session;
        if (session.InCaptcha)
        {
            return;
        }

        session.InCaptcha = true;
        NewCaptchaCode();
        CaptchaShown?.Invoke();
    }

    /// <summary>
    /// A wrong answer or a timeout. VB6 only logged out on a timeout; a third wrong answer just stopped the game loop
    /// (InGame = False) with the socket still open, so both log out here.
    /// </summary>
    private void FailCaptchaAttempt()
    {
        var session = State.Session;
        session.CaptchaTries++;
        session.CaptchaCountdown = CaptchaSeconds;
        if (session.CaptchaTries >= CaptchaAttempts)
        {
            session.InCaptcha = false;
            Logout();
            CaptchaFailed?.Invoke();
            return;
        }

        session.CaptchaCode = RandomCaptchaCode();
    }

    private static string RandomCaptchaCode() =>
        string.Create(7, 0, (chars, _) =>
        {
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = CaptchaCharacters[Random.Shared.Next(CaptchaCharacters.Length)];
            }
        });

    // ---- Handlers (VB6 modHandleData) ----

    private void HandleSendPing(PacketReader r)
    {
        State.Session.Ping = Environment.TickCount64 - State.Session.PingStart;
        PingMeasured?.Invoke(State.Session.Ping);
    }

    /// <summary>
    /// The game clock: hours, minutes, seconds, game seconds per real second, then the deathmatch seconds left. The
    /// copy sent to one player on login has no deathmatch time (VB6 <c>SendClientTimeTo</c>), so it is only read
    /// when present.
    /// </summary>
    private void HandleClientTime(PacketReader r)
    {
        var session = State.Session;
        session.GameHours = r.ReadByte();
        session.GameMinutes = r.ReadByte();
        session.GameSeconds = r.ReadByte();
        session.GameSecondsPerSecond = r.ReadByte();
        if (r.Remaining >= 4)
        {
            session.CtfTime = r.ReadInt32();
        }
    }

    /// <summary>VB6 <c>HandleFlash</c>. VB6 checked the target against <c>MAX_MAP_NPCS</c> for players too; players are checked against <c>MAX_PLAYERS</c>.</summary>
    private void HandleFlash(PacketReader r)
    {
        var target = r.ReadInt32();
        var isNpc = r.ReadByte() == 1;
        var flashes = isNpc ? State.Session.NpcFlashUntil : State.Session.PlayerFlashUntil;
        if (target < 1 || target >= flashes.Length)
        {
            return;
        }

        flashes[target] = Environment.TickCount64 + 200;
        Flashed?.Invoke(target, isNpc);
    }

    private void HandleSpecialEffect(PacketReader r)
    {
        var effectType = r.ReadInt32();
        var session = State.Session;
        var effects = State.Effects;
        switch (effectType)
        {
            case EffectFadeIn:
                session.FadeType = 1;
                session.FadeAmount = 0;
                break;
            case EffectFadeOut:
                session.FadeType = 0;
                session.FadeAmount = 255;
                break;
            case EffectFlash:
                session.ScreenFlashUntil = Environment.TickCount64 + 150;
                break;
            case EffectFog:
                effects.Fog = r.ReadInt32();
                effects.FogSpeed = r.ReadInt32();
                effects.FogOpacity = r.ReadInt32();
                break;
            case EffectWeather:
                effects.Weather = r.ReadInt32();
                effects.WeatherIntensity = r.ReadInt32();
                break;
            case EffectTint:
                effects.TintRed = r.ReadInt32();
                effects.TintGreen = r.ReadInt32();
                effects.TintBlue = r.ReadInt32();
                effects.TintAlpha = r.ReadInt32();
                break;
        }

        SpecialEffect?.Invoke(effectType);
    }

    /// <summary>VB6 <c>HandleSound</c>. VB6 dropped sounds on row 0 (<c>Y &lt; 1</c>); every row on the map plays now.</summary>
    private void HandleSound(PacketReader r)
    {
        var x = r.ReadInt32();
        var y = r.ReadInt32();
        var entityType = r.ReadInt32();
        var entityNum = r.ReadInt32();
        if (x < 0 || x > State.Map.MaxX || y < 0 || y > State.Map.MaxY || entityNum <= 0)
        {
            return;
        }

        MapSoundPlayed?.Invoke(new MapSound(x, y, entityType, entityNum));
    }

    private void HandlePlayerLogOutTimer(PacketReader r)
    {
        if (PlayerAt(r.ReadInt32()) is not { } player)
        {
            return;
        }

        player.TenSecondLogoutTimer = r.ReadInt32();
    }
}

/// <summary>A sound to play at a map tile (VB6 <c>PlayMapSound</c> arguments).</summary>
public readonly record struct MapSound(int X, int Y, int EntityType, int EntityNum);
