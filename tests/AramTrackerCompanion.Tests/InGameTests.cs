using System.Net;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.App;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Insights;

namespace AramTrackerCompanion.Tests;

// What the window works out while a game is played: the prices and parts of the build's items, what the other team's
// items give them, and which panels the player turned off.
public class InGameTests
{
    // A few items as Data Dragon writes them: Lost Chapter and Blasting Wand go into Luden's Echo, Boots into Sorcerer's
    // Shoes. Muramana only comes from Manamune, and the Arena item isn't on Howling Abyss.
    internal const string ItemJson = """
        {
          "type": "item",
          "data": {
            "1001": { "name": "Boots", "gold": { "base": 300, "purchasable": true, "total": 300 }, "maps": { "11": true, "12": true }, "stats": { "FlatMovementSpeedMod": 25 } },
            "1026": { "name": "Blasting Wand", "gold": { "base": 850, "purchasable": true, "total": 850 }, "maps": { "12": true }, "stats": { "FlatMagicDamageMod": 45 } },
            "1027": { "name": "Sapphire Crystal", "gold": { "base": 300, "purchasable": true, "total": 300 }, "maps": { "12": true }, "stats": { "FlatMPPoolMod": 300 } },
            "1029": { "name": "Cloth Armor", "gold": { "base": 300, "purchasable": true, "total": 300 }, "maps": { "12": true }, "stats": { "FlatArmorMod": 15 } },
            "1033": { "name": "Null-Magic Mantle", "gold": { "base": 400, "purchasable": true, "total": 400 }, "maps": { "12": true }, "stats": { "FlatSpellBlockMod": 25 } },
            "1052": { "name": "Amplifying Tome", "gold": { "base": 400, "purchasable": true, "total": 400 }, "maps": { "12": true }, "stats": { "FlatMagicDamageMod": 20 } },
            "3020": { "name": "Sorcerer's Shoes", "gold": { "base": 800, "purchasable": true, "total": 1100 }, "from": ["1001"], "maps": { "12": true }, "stats": { "FlatMovementSpeedMod": 45 } },
            "3042": { "name": "Muramana", "gold": { "base": 2900, "purchasable": false, "total": 2900 }, "maps": { "12": true }, "stats": { "FlatPhysicalDamageMod": 35 } },
            "3802": { "name": "Lost Chapter", "gold": { "base": 500, "purchasable": true, "total": 1200 }, "from": ["1052", "1027"], "maps": { "12": true }, "stats": { "FlatMagicDamageMod": 40 } },
            "6655": { "name": "Luden's Echo", "gold": { "base": 700, "purchasable": true, "total": 2750 }, "from": ["3802", "1026"], "maps": { "12": true }, "stats": { "FlatMagicDamageMod": 100 } },
            "3065": { "name": "Spirit Visage", "gold": { "base": 800, "purchasable": true, "total": 2700 }, "from": ["1033"], "maps": { "12": true }, "stats": { "FlatSpellBlockMod": 60, "FlatHPPoolMod": 400 } },
            "3068": { "name": "Sunfire Aegis", "gold": { "base": 700, "purchasable": true, "total": 2800 }, "from": ["1029"], "maps": { "12": true }, "stats": { "FlatArmorMod": 50, "FlatHPPoolMod": 350 } },
            "223068": { "name": "Sunfire Aegis", "gold": { "base": 0, "purchasable": true, "total": 0 }, "maps": { "30": true }, "stats": { "FlatArmorMod": 50 } }
          }
        }
        """;

    private static readonly string Versions = """["16.24.1", "16.23.1"]""";

    [Fact]
    public void Over_the_game_starts_with_fewer_panels_than_the_window_even_for_settings_from_before()
    {
        using var directory = new TempDirectory();
        // Settings from before over the game had its own: only the window's.
        File.WriteAllText(Path.Combine(directory.Path, "settings.json"), """{ "HiddenPanels": ["goals"] }""");
        var settings = new AramTrackerCompanion.Settings.SettingsService(directory.Path);

        Assert.Equal(["goals"], settings.Read(s => s.HiddenPanels));
        Assert.Equal(["build", "goals"], settings.Read(s => s.HiddenOverPanels));

        // Over the game: the column has what's on there, and turning one on there leaves the window as it was.
        var (column, _) = InGamePanels.Over(settings.Read(s => s.HiddenOverPanels), [], new HashSet<string> { "next", "build", "skills", "them", "goals" });
        Assert.Equal(["next", "skills", "them"], column);
        Assert.Equal(["goals"], InGamePanels.Turn(settings.Read(s => s.HiddenOverPanels), "build", on: true));
    }

    [Fact]
    public void Items_are_read_for_howling_abyss_with_their_price_parts_and_defences()
    {
        var items = ItemCatalog.Parse(ItemJson);

        Assert.DoesNotContain(223068, items.Keys);
        Assert.Equal(new[] { 3802, 1026 }, items[6655].From);
        Assert.Equal(2750, items[6655].Gold);
        Assert.Equal((50, 0), (items[3068].Armor, items[3068].MagicResist));
        Assert.Equal((0, 60), (items[3065].Armor, items[3065].MagicResist));
        Assert.False(items[3042].Purchasable);
        Assert.True(items[1001].Purchasable);
    }

    [Fact]
    public async Task A_short_item_list_is_not_taken_and_a_good_one_is_kept_for_next_time()
    {
        using var directory = new TempDirectory();

        // The fixture alone is short of the hundred items a real list has, so it isn't used.
        using (var shortList = new ItemCatalog(directory.Path, new StubHandler((request, _) => StubHandler.Json(HttpStatusCode.OK, request.RequestUri!.AbsolutePath.EndsWith("versions.json", StringComparison.Ordinal) ? Versions : ItemJson))))
        {
            await shortList.LoadAsync(CancellationToken.None);
            Assert.Empty(shortList.Items);
        }

        var many = string.Join(",", Enumerable.Range(5000, 120).Select(id => $"\"{id}\": {{ \"name\": \"Item {id}\", \"gold\": {{ \"total\": 100, \"purchasable\": true }}, \"maps\": {{ \"12\": true }} }}"));
        var full = ItemJson.Replace("\"data\": {", "\"data\": {" + many + ",", StringComparison.Ordinal);

        using (var online = new ItemCatalog(directory.Path, new StubHandler((request, _) => StubHandler.Json(HttpStatusCode.OK, request.RequestUri!.AbsolutePath.EndsWith("versions.json", StringComparison.Ordinal) ? Versions : full))))
        {
            await online.LoadAsync(CancellationToken.None);
            Assert.Equal("Luden's Echo", online.Find(6655)?.Name);
        }

        // Offline, what was kept is used.
        using var offline = new ItemCatalog(directory.Path, new StubHandler((_, _) => throw new HttpRequestException("offline")));
        await offline.LoadAsync(CancellationToken.None);
        Assert.Equal(new[] { 3802, 1026 }, offline.Find(6655)?.From);
    }

    [Fact]
    public void The_build_guides_items_come_with_every_part_they_are_built_from()
    {
        using var directory = new TempDirectory();
        using var catalog = Catalog(directory);
        var guide = new ChampionGuideResponse(99, 2400, "16.24", "26.24", 100, 52, [], [], [], [], [], null, Sets:
        [
            new GuideSet("ap", "AP", 90, 100, 52, new GuideCore(60, 66, 54), [
                new GuidePlace(1, true, 60, [new GuideOption(6655, "Luden's Echo", null, 40, 66, null), new GuideOption(9999, "Not on this map", null, 20, 33, null)], "core"),
                new GuidePlace(2, false, 50, [new GuideOption(3020, "Sorcerer's Shoes", null, 50, 100, null)], "boots"),
            ], null),
        ]);

        var recipes = AppStateBuilder.Recipes(guide, catalog).ToDictionary(r => r.Id);

        Assert.Equal(new[] { 1001, 1026, 1027, 1052, 3020, 3802, 6655 }, recipes.Keys.Order());
        Assert.Equal(new[] { 1052, 1027 }, recipes[3802].From);
        Assert.Equal(1200, recipes[3802].Gold);
        Assert.Empty(AppStateBuilder.Recipes(null, catalog));
        Assert.Empty(AppStateBuilder.Recipes(guide, null));
    }

    [Fact]
    public void The_other_teams_items_add_up_against_physical_and_magic_damage()
    {
        using var directory = new TempDirectory();
        using var catalog = Catalog(directory);
        LiveItem Item(int id) => new(id, "", 0);

        var theirs = AppStateBuilder.Theirs(
            [
                (new ChampRef(89, "Leona", "Leona"), [Item(3068), Item(1029), Item(3065)]),
                (new ChampRef(99, "Lux", "Lux"), [Item(6655), Item(1033), Item(2003)]),
                (new ChampRef(51, "Caitlyn", "Caitlyn"), []),
            ],
            catalog.Find)!;

        Assert.Equal((65, 85), (theirs.Armor, theirs.MagicResist));
        Assert.Equal((65, 60), (theirs.Players[0].Armor, theirs.Players[0].MagicResist));
        Assert.Equal((0, 25), (theirs.Players[1].Armor, theirs.Players[1].MagicResist));
        Assert.Equal((0, 0), (theirs.Players[2].Armor, theirs.Players[2].MagicResist));
        Assert.Null(AppStateBuilder.Theirs([], catalog.Find));
    }

    [Fact]
    public void Panels_are_turned_off_and_on_by_name_and_stay_in_their_order()
    {
        var hidden = InGamePanels.Turn([], "goals", on: false);
        hidden = InGamePanels.Turn(hidden, "next", on: false);
        Assert.Equal(["next", "goals"], hidden);

        Assert.Equal(["goals"], InGamePanels.Turn(hidden, "next", on: true));
        // A name that isn't a panel, kept from an older version or sent by mistake, changes nothing and is dropped.
        Assert.Equal(["next", "goals"], InGamePanels.Turn([.. hidden, "scoreboard"], "scoreboard", on: false));
        Assert.Equal(["next", "goals"], InGamePanels.Turn(hidden, null, on: false));
    }

    [Fact]
    public void Panels_split_out_of_the_column_go_in_windows_of_their_own_and_only_ones_this_game_has()
    {
        // The player's own example: only the next item and the skills, each in a window of its own.
        HashSet<string> every = [.. InGamePanels.All];
        var (column, loose) = InGamePanels.Over(["build", "them", "augments", "goals"], ["skills", "next"], every);
        Assert.Empty(column);
        Assert.Equal(["next", "skills"], loose);

        // Only panels with something to show this game, and never one that's off.
        (column, loose) = InGamePanels.Over(["goals"], ["augments", "skills", "goals"], new HashSet<string> { "next", "build", "them", "goals", "augments" });
        Assert.Equal(["next", "build", "them"], column);
        Assert.Equal(["augments"], loose);

        // A split panel with nothing this game, and the rest off, leave an empty column: it isn't drawn.
        (column, _) = InGamePanels.Over(["build", "them", "augments", "goals"], ["next", "skills"], new HashSet<string> { "next", "build", "them", "skills" });
        Assert.Empty(column);

        Assert.Equal(["next", "skills"], InGamePanels.Split(["skills"], "next", split: true));
        Assert.Equal(["skills"], InGamePanels.Split(["skills", "next"], "next", split: false));
        Assert.Equal(["skills"], InGamePanels.Split(["skills"], "scoreboard", split: true));
    }

    [Fact]
    public void A_split_panel_stays_where_it_was_put_on_the_games_picture_and_always_whole_on_it()
    {
        var game = new Rectangle(0, 0, 1920, 1080);

        // Put in the top left quarter and made wider, it's there again on a game twice the size, as wide for it.
        var saved = LoosePlacement.Save(new Rectangle(480, 270, 480, 300), game);
        var twice = LoosePlacement.On(new Rectangle(0, 0, 3840, 2160), 2, saved, Point.Empty, 300);
        Assert.Equal((new Point(960, 540), 960), (twice.Location, twice.Width));

        // A place kept before split panels could be made wider is still that place, as wide as the column's panels.
        var old = LoosePlacement.On(game, 1, "0.25,0.25", Point.Empty, 300);
        Assert.Equal((new Point(480, 270), LoosePlacement.Width), (old.Location, old.Width));

        // Never narrower or wider than a panel can be, however it was kept.
        Assert.Equal(LoosePlacement.Narrowest, LoosePlacement.On(game, 1, "0.1,0.1,0.01", Point.Empty, 300).Width);
        Assert.Equal(LoosePlacement.Widest, LoosePlacement.On(game, 1, "0.1,0.1,0.9", Point.Empty, 300).Width);

        // New: where it's asked for, beside the column on its left, by the height it was at in the column.
        var column = new Rectangle(1566, 97, 340, 659);
        var beside = LoosePlacement.Beside(game, 1, column, 200);
        Assert.Equal(new Point(1566 - LoosePlacement.Width - 10, 297), beside);
        Assert.Equal(beside, LoosePlacement.On(game, 1, null, beside, 300).Location);

        // Dragged half off the game, or kept from a bigger one: back on it, whole.
        var off = LoosePlacement.On(game, 1, "0.98,0.95", Point.Empty, 300);
        Assert.True(game.Contains(off), $"{off} is off the game");
        Assert.Equal(LoosePlacement.Width, off.Width);

        // Something that isn't a place is the asked-for place.
        Assert.Equal(new Point(50, 60), LoosePlacement.On(game, 1, "nowhere", new Point(50, 60), 300).Location);

        // A new one keeps out of the way of the ones already there: below them, or on their left when there's no room.
        var there = new Rectangle(592, 129, 324, 200);
        Assert.Equal(new Point(592, 339), LoosePlacement.Clear(new Rectangle(592, 81, 324, 300), [there], game, 10).Location);
        var tall = new Rectangle(592, 100, 324, 900);
        var left = LoosePlacement.Clear(new Rectangle(592, 300, 324, 300), [tall], game, 10);
        Assert.False(left.IntersectsWith(tall));
        Assert.True(left.Right <= tall.Left);
    }

    [Fact]
    public void A_panel_counts_as_there_only_when_the_game_has_something_for_it()
    {
        PlayingPart Playing(ChampionGuideResponse? guide, int goals = 0, string? eventName = null) => new(
            true, 300, new ChampRef(99, "Lux", "Lux"), 0, [], 1200, guide, null,
            [.. Enumerable.Range(0, goals).Select(i => new LiveGoalPart($"Goal {i}", null, "quest", 1, 2, "this game", null))], eventName);
        var place = new GuidePlace(1, true, 10, [new GuideOption(6655, "Luden's Echo", null, 10, 100, null)], "core");
        var withSkills = new ChampionGuideResponse(99, 450, null, null, 10, null, [], [], [], [], [], null,
            Sets: [new GuideSet("ap", "AP", 10, 100, null, null, [place], null, Skills: new GuideSkills(["Q", "E", "W"], [], 10, 100, null))]);
        var withoutSkills = withSkills with { Sets = [withSkills.Sets![0] with { Skills = null }] };

        Assert.Empty(InGamePanels.Drawable(null, 450));
        Assert.Equal(["next", "them"], InGamePanels.Drawable(Playing(null), 450).Order());
        Assert.Equal(["build", "next", "them"], InGamePanels.Drawable(Playing(withoutSkills), 450).Order());
        Assert.Equal(["augments", "build", "goals", "next", "skills", "them"], InGamePanels.Drawable(Playing(withSkills, goals: 1), 2400).Order());
        Assert.Contains("goals", InGamePanels.Drawable(Playing(null, eventName: "Winter Brawl"), 450));
    }

    private static ItemCatalog Catalog(TempDirectory directory)
    {
        var catalog = new ItemCatalog(directory.Path, new StubHandler((_, _) => throw new HttpRequestException("offline")));
        catalog.Use(ItemCatalog.Parse(ItemJson));
        return catalog;
    }
}
