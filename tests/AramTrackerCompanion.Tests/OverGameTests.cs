using System.Drawing;
using AramTrackerCompanion.App;

namespace AramTrackerCompanion.Tests;

public class OverGameTests
{
    // ---- The keys

    [Theory]
    [InlineData("Ctrl+Shift+Space", 0x6u, 0x20u)]
    [InlineData("alt+b", 0x1u, 0x42u)]
    [InlineData("Ctrl+F9", 0x2u, 0x78u)]
    [InlineData("Ctrl+Alt+Num5", 0x3u, 0x65u)]
    [InlineData("Ctrl+`", 0x2u, 0xC0u)]
    public void Keys_are_read_the_way_windows_takes_them(string keys, uint modifiers, uint key)
    {
        Assert.Equal((modifiers, key), OverKeys.Parse(keys));
    }

    [Theory]
    [InlineData("Space")]
    [InlineData("Shift+A")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Ctrl+A")]
    [InlineData("Ctrl+Escape")]
    [InlineData("Win+A")]
    [InlineData("")]
    [InlineData(null)]
    public void Keys_without_ctrl_or_alt_or_with_a_key_it_doesnt_take_are_refused(string? keys)
    {
        Assert.Null(OverKeys.Parse(keys));
        Assert.Null(OverKeys.Normal(keys));
    }

    [Theory]
    [InlineData("shift+ctrl+space", "Ctrl+Shift+Space")]
    [InlineData("Alt + q", "Alt+Q")]
    [InlineData("ctrl+pageup", "Ctrl+PageUp")]
    [InlineData("Ctrl+num7", "Ctrl+Num7")]
    [InlineData("ctrl+f12", "Ctrl+F12")]
    public void Keys_are_kept_written_one_way(string keys, string normal)
    {
        Assert.Equal(normal, OverKeys.Normal(keys));
    }

    // ---- Where it goes

    [Fact]
    public void Over_a_game_it_sits_on_the_right_between_the_score_and_the_minimap()
    {
        var game = new Rectangle(0, 0, 1920, 1080);
        var place = OverPlacement.On(game, 1f);

        Assert.Equal(new Rectangle(1920 - 340 - 14, 97, 340, 658), place);
        Assert.True(place.Bottom < game.Bottom * 0.72, "The minimap stays clear.");
    }

    [Fact]
    public void A_small_game_still_gets_a_window_as_large_as_it_can_be()
    {
        var game = new Rectangle(100, 50, 1024, 576);
        var place = OverPlacement.On(game, 1f, smallest: new Size(316, 520));

        Assert.True(place.Width >= 316 && place.Height >= 520);
        Assert.True(game.Contains(place), $"{place} is in {game}");
    }

    [Fact]
    public void Where_the_player_moved_it_is_kept_as_shares_of_the_game()
    {
        var game = new Rectangle(0, 0, 1920, 1080);
        var moved = new Rectangle(40, 200, 384, 540);
        var saved = OverPlacement.Save(moved, game);

        Assert.Equal(moved, OverPlacement.On(game, 1f, saved));

        // The same spot on a game twice the size.
        Assert.Equal(new Rectangle(80, 400, 768, 1080), OverPlacement.On(new Rectangle(0, 0, 3840, 2160), 2f, saved));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("0.1,0.1,0,0")]
    [InlineData("5,5,0.2,0.5")]
    public void A_place_that_makes_no_sense_gives_the_usual_one(string saved)
    {
        var game = new Rectangle(0, 0, 1920, 1080);

        Assert.Equal(OverPlacement.On(game, 1f), OverPlacement.On(game, 1f, saved));
    }

    [Fact]
    public void A_saved_place_off_the_game_is_pulled_back_onto_it()
    {
        var game = new Rectangle(0, 0, 1920, 1080);
        var place = OverPlacement.On(game, 1f, "0.95,0.9,0.2,0.5");

        Assert.True(game.Contains(place), $"{place} is in {game}");
    }

    // ---- See-through

    [Theory]
    [InlineData(70, 70)]
    [InlineData(74, 70)]
    [InlineData(66, 70)]
    [InlineData(10, 50)]
    [InlineData(0, 50)]
    [InlineData(140, 100)]
    public void How_see_through_is_kept_in_tens_and_never_past_half(int asked, int kept)
    {
        Assert.Equal(kept, SeeThrough.Clamp(asked));
    }
}
