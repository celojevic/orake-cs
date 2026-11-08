using Orake.Client.Core.State;
using Orake.Client.Graphics;

namespace Orake.Client.Ui.Windows;

/// <summary>
/// The deathmatch trainer's team choice (VB6 <c>frmDM</c>, opened by <c>HandleDMTrainer</c> through
/// <see cref="Core.Features.MinigameFeature.TrainerOpened"/>): pick a game type, then the red or blue team; or leave
/// the match, or cancel.
/// </summary>
/// <remarks>
/// Changed from VB6: the empty "Games To Join" list and the off-form picture box (create / look for games, never
/// wired up) are left out. "Team Deathmatch" stays disabled, as in VB6.
/// </remarks>
public sealed class DeathMatchWindow : FormWindow
{
    /// <summary>The game modes the TeamChoice packet carries (VB6 <c>Option1</c> = 1, <c>Option2</c> = 2).</summary>
    public const int Deathmatch = 1, CaptureTheFlag = 2;

    private readonly FormButton _deathmatch;
    private readonly FormButton _ctf;
    private int _gameMode;

    public DeathMatchWindow(Hud hud) : base(hud, GuiWindowId.DeathMatch, "Competition Generator !")
    {
        var title = Label("Choose a Team & Game Type !!", 76, 10);
        title.Colour = VbColors.Yellow;
        _deathmatch = Button(string.Empty, 16, 36, 120, 17, () => GameMode = Deathmatch);
        _deathmatch.Enabled = false;
        _ctf = Button(string.Empty, 144, 36, 140, 17, () => GameMode = CaptureTheFlag);
        GameMode = 0;
        Button("RED TEAM", 8, 64, 89, 25, () => ChooseTeam(MinigameState.TeamRed));
        Button("BLUE TEAM", 199, 64, 89, 25, () => ChooseTeam(MinigameState.TeamBlue));
        Button("Leave Match", 96, 104, 97, 25, () =>
        {
            Client.Minigames.SendLeaveTeam();
            Close();
        });
        Button("Cancel", 96, 144, 97, 33, () =>
        {
            Client.Minigames.SendCancelDM();
            Close();
        });
        Client.Minigames.TrainerOpened += () => Hud.SetVisible(GuiWindowId.DeathMatch, true);
    }

    /// <summary>The chosen game type, 0 for none (VB6 <c>Option1</c>/<c>Option2</c>).</summary>
    public int GameMode
    {
        get => _gameMode;
        private set
        {
            _gameMode = value;
            _deathmatch.Text = (value == Deathmatch ? "(*)" : "( )") + " Team Deathmatch";
            _ctf.Text = (value == CaptureTheFlag ? "(*)" : "( )") + " Team Capture The Flag";
        }
    }

    /// <summary>Each time the form loads no option is chosen (VB6 unloaded the form after every answer).</summary>
    public override void Opened() => GameMode = 0;

    /// <summary>VB6 <c>Command2_Click</c>/<c>Command3_Click</c>: needs a game type.</summary>
    private void ChooseTeam(int team)
    {
        if (GameMode <= 0)
        {
            Notice("Please choose a Game Mode!");
            return;
        }

        Client.Minigames.SendTeamChoice(team, GameMode);
        Close();
    }
}
