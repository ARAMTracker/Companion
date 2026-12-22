using System.Text.Json;
using AramTrackerCompanion.Tracking;

namespace AramTrackerCompanion.Tests;

public class ClientTimelineTests
{
    private static readonly int[] Sent = [2400, 450];

    // A timeline as the client gives one: frames with their events, by participant id.
    private static JsonElement Timeline(bool underInfo = false)
    {
        var frames = """
            [
              {"events": [], "timestamp": 0},
              {"events": [
                {"type": "ITEM_PURCHASED", "participantId": 1, "itemId": 1001, "timestamp": 3200},
                {"type": "ITEM_PURCHASED", "participantId": 1, "itemId": 2003, "timestamp": 4100},
                {"type": "ITEM_PURCHASED", "participantId": 1, "itemId": 1036, "timestamp": 5000},
                {"type": "ITEM_UNDO", "participantId": 1, "beforeId": 1036, "afterId": 0, "timestamp": 6000},
                {"type": "SKILL_LEVEL_UP", "participantId": 1, "skillSlot": 1, "levelUpType": "NORMAL", "timestamp": 7000},
                {"type": "SKILL_LEVEL_UP", "participantId": 1, "skillSlot": 3, "levelUpType": "NORMAL", "timestamp": 8000},
                {"type": "SKILL_LEVEL_UP", "participantId": 1, "skillSlot": 2, "levelUpType": "EVOLVE", "timestamp": 9000},
                {"type": "SKILL_LEVEL_UP", "participantId": 2, "skillSlot": 2, "levelUpType": "NORMAL", "timestamp": 7000},
                {"type": "CHAMPION_KILL", "killerId": 1, "victimId": 6, "timestamp": 90000}
              ], "timestamp": 60000},
              {"events": [
                {"type": "SKILL_LEVEL_UP", "participantId": 1, "skillSlot": 4, "levelUpType": "NORMAL", "timestamp": 400000},
                {"type": "ITEM_PURCHASED", "participantId": 1, "itemId": 6653, "timestamp": 410500}
              ], "timestamp": 120000}
            ]
            """;

        return JsonDocument.Parse(underInfo ? "{\"info\": {\"frames\": " + frames + "}}" : "{\"frames\": " + frames + ", \"frameInterval\": 60000}").RootElement;
    }

    [Fact]
    public void Gives_every_player_their_skill_order_and_purchases()
    {
        var game = Fixtures.MayhemGame();
        var match = MatchMapper.Map(game, Sent).Match!;

        var found = ClientTimeline.Apply(match, Timeline(), game);

        var first = match.Participants.Single(p => p.Puuid == "00000000-0000-4000-8000-000000000001");
        Assert.Equal("QER", first.Skills);
        Assert.Equal(new List<long[]> { new long[] { 1001, 3 }, new long[] { 2003, 4 }, new long[] { 6653, 410 } }, first.Purchases!);
        Assert.Equal("W", match.Participants.Single(p => p.Puuid == "00000000-0000-4000-8000-000000000002").Skills);
        Assert.Null(match.Participants.Single(p => p.Puuid == "00000000-0000-4000-8000-000000000003").Purchases);
        Assert.Contains("skill orders for 2, purchases for 1", found);
    }

    [Fact]
    public void Reads_frames_under_info_too_and_says_when_there_is_nothing()
    {
        var game = Fixtures.MayhemGame();
        var match = MatchMapper.Map(game, Sent).Match!;

        ClientTimeline.Apply(match, Timeline(underInfo: true), game);
        Assert.Equal("QER", match.Participants[0].Skills);

        var other = MatchMapper.Map(game, Sent).Match!;
        Assert.Equal("no timeline", ClientTimeline.Apply(other, null, game));
        Assert.StartsWith("no frames, only httpStatus", ClientTimeline.Apply(other, JsonDocument.Parse("""{"httpStatus": 404, "message": "not found"}""").RootElement, game));
        Assert.All(other.Participants, p => Assert.Null(p.Skills));
    }

    [Fact]
    public void A_purchase_list_goes_to_the_website_as_pairs()
    {
        var game = Fixtures.MayhemGame();
        var match = MatchMapper.Map(game, Sent).Match!;
        ClientTimeline.Apply(match, Timeline(), game);

        var json = JsonSerializer.Serialize(match, AramTrackerCompanion.Api.AramTrackerApiService.Json);

        Assert.Contains("\"purchases\":[[1001,3],[2003,4],[6653,410]]", json);
        Assert.Contains("\"skills\":\"QER\"", json);
    }
}
