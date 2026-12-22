using AramTrackerCompanion.Api;
using AramTrackerCompanion.App;

namespace AramTrackerCompanion.Tests;

public class EveningFadeTests
{
    private static readonly EveningFade Dip = new(4, 64.2, 44.8, 17, 41);

    private static GamePart Game(bool win, bool remake = false) =>
        new("EUW1_1", new ChampRef(89, "Leona", "Leona"), win, remake, 5, 5, 10, 20_000, 1100, 0, 50, [], [], null, null);

    private static EveningPart Tonight(params GamePart[] games) =>
        new(true, games, games.Count(g => g.Win), games.Count(g => !g.Win), 100, 0);

    [Fact]
    public void After_two_lost_at_or_past_where_evenings_dip_it_says_how_they_tend_to_go()
    {
        var asked = 0;
        EveningFade? Ask()
        {
            asked++;
            return Dip;
        }

        Assert.Equal(new EveningFadePart(4, 64.2, 44.8, 17), AppStateBuilder.Fade(Tonight(Game(true), Game(false), Game(false)), Ask));

        // A remake in between doesn't break the run of losses.
        Assert.NotNull(AppStateBuilder.Fade(Tonight(Game(true), Game(false), Game(false, remake: true), Game(false)), Ask));
        Assert.Equal(2, asked);
    }

    [Fact]
    public void Nothing_is_said_or_asked_after_a_win_early_in_an_evening_or_between_evenings()
    {
        var asked = 0;
        EveningFade? Ask()
        {
            asked++;
            return Dip;
        }

        Assert.Null(AppStateBuilder.Fade(Tonight(Game(false), Game(false), Game(true)), Ask));
        Assert.Null(AppStateBuilder.Fade(Tonight(Game(false)), Ask));
        Assert.Null(AppStateBuilder.Fade(Tonight(Game(true), Game(false), Game(false)) with { Live = false }, Ask));
        Assert.Equal(0, asked);

        // Two lost, but the next game is only the third: the evenings dip from the fourth.
        Assert.Null(AppStateBuilder.Fade(Tonight(Game(false), Game(false)), Ask));

        // Evenings that hold up have nothing to say.
        Assert.Null(AppStateBuilder.Fade(Tonight(Game(true), Game(false), Game(false)), () => null));
    }
}
