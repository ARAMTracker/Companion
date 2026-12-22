using System.Globalization;
using AramTrackerCompanion.Game;

namespace AramTrackerCompanion.Insights;

internal enum CandidateSource
{
    Current,
    Bench,
    Teammate,

    // Offered to the player to pick from, in a mode that offers champions (Mayhem).
    Offer,
}

internal enum AdviceKind
{
    Waiting,
    Keep,
    Swap,
    Trade,
    Reroll,

    // Champions offered to pick from, and the player has none yet.
    Choose,
}

// Tone: 1 helps, -1 hurts, 0 is only information.
internal sealed record Reason(string Text, int Tone);

internal sealed record PlayRecord(int Games, int Wins)
{
    public double WinRate => Games == 0 ? 0 : (double)Wins / Games * 100;
}

internal sealed record Candidate(
    int ChampionId,
    CandidateSource Source,
    int? OwnerCellId,
    bool Available,
    double Score,
    int PopulationGames,
    double? PopulationWinRate,
    int MyGames,
    double? MyWinRate,
    int? Mastery,
    IReadOnlyList<Reason> Reasons);

// What stands out in champion select, said as what's there and how it compares, never as what to do: Riot's rules for
// apps say they may highlight a choice, never make it. Kind says which comparison it is (the bench, a teammate's
// champion, a reroll, or the player's own), for the window to show.
internal sealed record Advice(AdviceKind Kind, int? ChampionId, int? CellId, double Gain, string Headline, string Detail);

internal sealed record TeamShape(int Frontline, int Magic, int Physical, int Ranged, IReadOnlyList<string> Notes);

internal sealed record Suggestions(IReadOnlyList<Candidate> Candidates, Advice Advice, TeamShape Team, double? RerollScore);

// Something only some champions count for: an open quest about a class ("Play 2 games as a tank" is "Specialist",
// "Tank"), or a live event with a board of its own.
internal sealed record Goal(string Name, string ChampionTag, double Weight = SuggestionEngine.GoalWeight);

internal sealed class SuggestionInput
{
    public IReadOnlyList<Goal> Goals { get; init; } = [];

    public required ChampSelectInfo Session { get; init; }

    public required IReadOnlyDictionary<int, ChampionInfo> Champions { get; init; }

    public string ModeLabel { get; init; } = "ARAM";

    // The points the player can expect on each champion, from the website. With them a score is in points.
    public IReadOnlyDictionary<int, int>? Expected { get; init; }

    public IReadOnlyDictionary<int, PlayRecord>? Population { get; init; }

    public IReadOnlyDictionary<int, PlayRecord>? Personal { get; init; }

    public IReadOnlyDictionary<int, int>? Mastery { get; init; }

    public IReadOnlySet<int>? Pickable { get; init; }

    // The champions offered to the player to pick from, while they have none (Mayhem).
    public IReadOnlyList<int> Offered { get; init; } = [];

    public IReadOnlySet<int>? Pool { get; init; }
}

// Ranks the champions a player could end up on in ARAM champion select: their own, the bench's and, by trade, their
// teammates'.
//
// The month is a race for points, so a score is the points the player can expect on the champion, which the website
// works out from everyone's games and their own, plus what it adds to the team: a frontline, the damage type that's
// missing, range to poke with. A win is worth about 65 points more than a loss, so a win-rate point of fit is worth
// 0.65 points in wins alone, and about as much again in what a team that fits gets done.
//
// Without the website's points a score is 50 plus win-rate points instead: how the champion does in the mode, pulled
// towards 50% when there are few games, and how the player does on it next to their own usual, pulled towards their
// usual the same way, plus a little for knowing it (mastery stands in when the website has nothing).
//
// The parts are guesses with sensible sizes, not a model of the game, so the app shows the reasons with the order.
internal static class SuggestionEngine
{
    // How many games of 50% each win rate is pulled towards. Champions' ARAM win rates spread by about 3.5 points,
    // so a prior of p(1 - p) / spread² ≈ 200 games; a player's own champions spread more, so theirs is weaker.
    public const double PopulationPrior = 200;
    public const double PersonalPrior = 50;
    public const double PersonalWeight = 1.0;

    // A quest or mission the champion moves, and a first win for the collection: small, so they tip close calls.
    public const double GoalWeight = 1.0;
    public const double CollectionWeight = 0.3;

    // In a class weekend only its champions score at all, so it's worth more than a quest: a close call goes to them.
    public const double EventWeight = 3.0;
    private const int CollectionMinimumGames = 30;

    private const double SwapMargin = 1.5;
    private const double TradeMargin = 3.0;
    private const double RerollMargin = 1.5;

    // Points against win-rate points: what a swap has to gain, and what fitting the team is worth, in points.
    private const double PointsMargin = 2.0;
    private const double PointsFit = 1.3;

    public static Suggestions Suggest(SuggestionInput input)
    {
        var session = input.Session;
        var me = session.Me;
        var teammates = session.MyTeam.Where(member => !member.IsMe && member.ChampionId > 0).ToList();
        var myBaseline = Baseline(input.Personal);
        var candidates = new List<Candidate>();

        if (me is { ChampionId: > 0 })
        {
            candidates.Add(Rate(input, me.ChampionId, CandidateSource.Current, null, true, Others(input, teammates, null, null), myBaseline));
        }
        else
        {
            foreach (var championId in input.Offered.Distinct())
            {
                candidates.Add(Rate(input, championId, CandidateSource.Offer, null, true, Others(input, teammates, null, null), myBaseline));
            }
        }

        foreach (var championId in session.Bench.Distinct())
        {
            var available = input.Pickable?.Contains(championId) ?? true;
            candidates.Add(Rate(input, championId, CandidateSource.Bench, null, available, Others(input, teammates, null, null), myBaseline));
        }

        foreach (var teammate in teammates)
        {
            var others = Others(input, teammates, teammate.CellId, me?.ChampionId);
            candidates.Add(Rate(input, teammate.ChampionId, CandidateSource.Teammate, teammate.CellId, session.CanTradeWith(teammate.CellId), others, myBaseline));
        }

        candidates = candidates
            .GroupBy(candidate => (candidate.ChampionId, candidate.Source))
            .Select(group => group.First())
            .OrderByDescending(candidate => candidate.Source == CandidateSource.Teammate ? candidate.Score - (TradeMargin * (InPoints(input) ? PointsMargin : 1) / 2) : candidate.Score)
            .ToList();

        var rerollScore = RerollScore(input, myBaseline);
        var team = Shape(session.MyTeam.Where(m => m.ChampionId > 0).Select(m => input.Champions.GetValueOrDefault(m.ChampionId)).OfType<ChampionInfo>().ToList());

        return new Suggestions(candidates, Decide(input, candidates, rerollScore), team, rerollScore);
    }

    // The champions offered to pick from (Mayhem): what stands out between them, and the choice stays the player's.
    private static Advice Choose(SuggestionInput input, List<Candidate> offers, double margin)
    {
        // In the order the game offers them, as its cards show them.
        var names = input.Offered.Where(id => offers.Any(c => c.ChampionId == id)).Distinct().Select(id => Name(input, id)).ToList();
        var headline = names.Count == 1 ? $"{names[0]} is offered" : $"{string.Join(", ", names.SkipLast(1))} or {names[^1]}";

        if (offers.Count == 1)
        {
            return new Advice(AdviceKind.Choose, offers[0].ChampionId, null, 0, headline, FirstGood(offers[0]) ?? "The champion the game offers you.");
        }

        var best = offers.MaxBy(c => c.Score)!;
        var next = offers.Where(c => c != best).MaxBy(c => c.Score)!;
        var gain = best.Score - next.Score;

        return gain >= SwapMargin * margin
            ? new Advice(AdviceKind.Choose, best.ChampionId, null, gain, headline, $"{Name(input, best.ChampionId)} is expected to do better on this team. {FirstGood(best) ?? ""}".Trim())
            : new Advice(AdviceKind.Choose, null, null, gain, headline, "About even on this team. Either does the job.");
    }

    private static Advice Decide(SuggestionInput input, List<Candidate> candidates, double? rerollScore)
    {
        var current = candidates.FirstOrDefault(c => c.Source == CandidateSource.Current);

        var margin = InPoints(input) ? PointsMargin : 1;

        if (current is null)
        {
            return candidates.Where(c => c.Source == CandidateSource.Offer).ToList() is { Count: > 0 } offers
                ? Choose(input, offers, margin)
                : new Advice(AdviceKind.Waiting, null, null, 0, "Waiting for your champion", "Suggestions start once the game hands you one.");
        }

        var currentName = Name(input, current.ChampionId);
        var bestSwap = candidates.FirstOrDefault(c => c.Source == CandidateSource.Bench && c.Available);
        var bestTrade = candidates.FirstOrDefault(c => c.Source == CandidateSource.Teammate && c.Available);
        var swapGain = bestSwap is null ? double.NegativeInfinity : bestSwap.Score - current.Score;
        var tradeGain = bestTrade is null ? double.NegativeInfinity : bestTrade.Score - current.Score;
        var rerollGain = rerollScore is { } reroll && input.Session.RerollsRemaining is > 0 ? reroll - current.Score : double.NegativeInfinity;

        // A trade needs the teammate to say yes, so the bench wins unless the trade is clearly better.
        if (swapGain >= SwapMargin * margin && swapGain >= rerollGain && swapGain + (TradeMargin * margin / 2) >= tradeGain)
        {
            return new Advice(AdviceKind.Swap, bestSwap!.ChampionId, null, swapGain, $"{Name(input, bestSwap.ChampionId)} is on the bench", FirstGood(bestSwap) ?? $"Expected to do better than {currentName} on this team.");
        }

        if (tradeGain >= TradeMargin * margin && tradeGain >= rerollGain)
        {
            return new Advice(AdviceKind.Trade, bestTrade!.ChampionId, bestTrade.OwnerCellId, tradeGain, $"A teammate has {Name(input, bestTrade.ChampionId)}", FirstGood(bestTrade) ?? $"Expected to suit you better than {currentName}, if they'd trade.");
        }

        if (rerollGain >= RerollMargin * margin)
        {
            return new Advice(AdviceKind.Reroll, current.ChampionId, null, rerollGain, $"Your pool beats {currentName} here", $"A random champion from your pool usually does better than {currentName} on this team.");
        }

        return candidates[0] == current
            ? new Advice(AdviceKind.Keep, current.ChampionId, null, 0, $"{currentName} does best here", FirstGood(current) ?? "Nothing on the bench does better.")
            : new Advice(AdviceKind.Keep, current.ChampionId, null, 0, $"Nothing clearly beats {currentName}", "What's on the bench is close, but not clearly better.");
    }

    private static Candidate Rate(SuggestionInput input, int championId, CandidateSource source, int? ownerCell, bool available, List<ChampionInfo> others, double myBaseline)
    {
        var reasons = new List<(Reason Reason, double Weight)>();
        var population = input.Population?.GetValueOrDefault(championId);
        var personal = input.Personal?.GetValueOrDefault(championId);
        var mastery = input.Mastery?.GetValueOrDefault(championId);

        var populationDelta = PopulationDelta(population);
        var personalDelta = PersonalDelta(personal, myBaseline);
        var comfort = Comfort(personal, input.Personal is null ? mastery : null);
        var champion = input.Champions.GetValueOrDefault(championId);
        var composition = 0.0;

        if (population is { Games: >= 5 })
        {
            // Few games are said as games, so nobody reads 9 of 10 as a 90% champion.
            var tone = populationDelta >= 1.0 ? 1 : populationDelta <= -1.0 ? -1 : 0;
            var text = population.Games < 40
                ? $"Won {population.Wins} of {population.Games} in {input.ModeLabel}"
                : tone < 0 ? $"Wins only {Percent(population.WinRate)} in {input.ModeLabel}" : $"Wins {Percent(population.WinRate)} in {input.ModeLabel}";
            reasons.Add((new Reason(text, tone), tone == 0 ? 0.1 : populationDelta));
        }

        if (personal is { Games: > 0 })
        {
            var tone = personal.Games < 3 ? 0 : personal.WinRate >= myBaseline * 100 + 5 ? 1 : personal.WinRate <= myBaseline * 100 - 10 ? -1 : 0;
            var text = personal.Games == 1
                ? personal.Wins == 1 ? "You won your one game on it" : "You lost your one game on it"
                : $"You've won {personal.Wins} of {personal.Games}";
            reasons.Add((new Reason(text, tone), personalDelta + comfort));
        }
        else if (input.Personal is null && mastery is >= 30_000)
        {
            reasons.Add((new Reason($"{mastery.Value / 1000:0}k mastery points", 1), comfort));
        }

        if (champion is not null)
        {
            foreach (var (reason, weight) in Fit(champion, others))
            {
                composition += weight;
                reasons.Add((reason, weight));
            }
        }

        var goals = 0.0;

        if (champion is not null && input.Goals.Where(g => champion.Tags.Contains(g.ChampionTag, StringComparer.OrdinalIgnoreCase)).MaxBy(g => g.Weight) is { } goal)
        {
            goals += goal.Weight;
            reasons.Add((new Reason($"Counts for {goal.Name}", 1), goal.Weight));
        }

        // Only for players with a collection to grow: for someone new nearly everything would say it.
        if (input.Personal is { } mine && mine.Values.Sum(r => r.Games) >= CollectionMinimumGames && personal is not { Wins: > 0 })
        {
            goals += CollectionWeight;
            reasons.Add((new Reason("A win adds it to your collection", 1), CollectionWeight));
        }

        var score = InPoints(input)
            ? ExpectedOn(input, championId) + ((composition + goals) * PointsFit)
            : 50 + populationDelta + personalDelta + comfort + composition + goals;

        return new Candidate(
            championId,
            source,
            ownerCell,
            available,
            Math.Round(score, 2),
            population?.Games ?? 0,
            population is { Games: > 0 } ? Math.Round(population.WinRate, 1) : null,
            personal?.Games ?? 0,
            personal is { Games: > 0 } ? Math.Round(personal.WinRate, 1) : null,
            mastery is > 0 ? mastery : null,
            reasons.OrderByDescending(r => Math.Abs(r.Weight)).Select(r => r.Reason).ToList());
    }

    // What one more champion does for a team of these.
    internal static IEnumerable<(Reason Reason, double Weight)> Fit(ChampionInfo candidate, List<ChampionInfo> others)
    {
        if (others.Count < 2)
        {
            yield break;
        }

        // The damage mix is the damage dealers'. A tank isn't counted, and isn't judged by it.
        var dealers = others.Where(o => !o.IsFrontline).ToList();
        var frontline = others.Count(o => o.IsFrontline);
        var magic = dealers.Count(o => o.Damage == DamageKind.Magic);
        var physical = dealers.Count(o => o.Damage == DamageKind.Physical);
        var ranged = others.Count(o => o.IsRanged);

        if (candidate.IsFrontline && frontline == 0)
        {
            yield return (new Reason("Your team's only frontline", 1), 2.0);
        }
        else if (!candidate.IsFrontline && frontline == 0 && others.Count >= 3)
        {
            yield return (new Reason("Still no frontline with it", -1), -0.5);
        }

        if (!candidate.IsFrontline && dealers.Count >= 2 && DamageFit(candidate.Damage, magic, physical) is { } damage)
        {
            yield return damage;
        }

        if (candidate.IsRanged && !candidate.IsFrontline && ranged <= 1 && others.Count >= 3)
        {
            yield return (new Reason("Adds range to poke with", 1), 0.75);
        }

        var sameKind = others.Count(o => o.PrimaryTag.Length > 0 && o.PrimaryTag == candidate.PrimaryTag);

        if (sameKind >= 2 && !candidate.IsFrontline)
        {
            yield return (new Reason($"A third {candidate.PrimaryTag.ToLowerInvariant()} on your team", -1), -0.5);
        }
    }

    private static (Reason Reason, double Weight)? DamageFit(DamageKind damage, int magic, int physical) => damage switch
    {
        DamageKind.Magic when magic == 0 => (new Reason("Adds the magic damage your team lacks", 1), 1.5),
        DamageKind.Physical when physical == 0 => (new Reason("Adds the physical damage your team lacks", 1), 1.5),
        DamageKind.Magic when magic >= 3 => (new Reason("Your team is heavy on magic damage already", -1), -1.0),
        DamageKind.Physical when physical >= 3 => (new Reason("Your team is heavy on physical damage already", -1), -1.0),
        _ => null,
    };

    /** A build style counts as a real option from this share of the champion's games. */
    public const double StyleMinimumShare = 10;

    private static readonly HashSet<string> PhysicalStyles = ["ad", "crit", "on-hit", "bruiser"];

    /// <summary>
    /// Which of the champion's build styles suits the team: tank for the only frontline, AP when the damage dealers
    /// have no magic damage, an AD style when they have no physical damage. Null when the most played one will do.
    /// </summary>
    /// <param name="styles">The champion's styles with their share of games, most played first.</param>
    internal static (string Key, string Reason)? Style(IReadOnlyList<(string Key, double Share)> styles, List<ChampionInfo> others)
    {
        var options = styles.Where(style => style.Share >= StyleMinimumShare).ToList();

        if (options.Count < 2 || others.Count < 2)
        {
            return null;
        }

        var dealers = others.Where(o => !o.IsFrontline).ToList();
        var magic = dealers.Count(o => o.Damage == DamageKind.Magic);
        var physical = dealers.Count(o => o.Damage == DamageKind.Physical);
        string? Has(Func<string, bool> fits) => options.Select(style => style.Key).FirstOrDefault(fits);

        if (others.All(o => !o.IsFrontline) && Has(key => key == "tank") is { } tank)
        {
            return (tank, "You're the only frontline");
        }

        if (dealers.Count >= 2 && magic == 0 && Has(key => key is "ap" or "hybrid") is { } ap)
        {
            return (ap, "Your team has no magic damage");
        }

        if (dealers.Count >= 2 && physical == 0 && Has(PhysicalStyles.Contains) is { } ad)
        {
            return (ad, "Your team has no physical damage");
        }

        return null;
    }

    internal static TeamShape Shape(IReadOnlyList<ChampionInfo> team)
    {
        var notes = new List<string>();
        var frontline = team.Count(c => c.IsFrontline);
        var magic = team.Count(c => !c.IsFrontline && c.Damage == DamageKind.Magic);
        var physical = team.Count(c => !c.IsFrontline && c.Damage == DamageKind.Physical);

        if (team.Count >= 3 && frontline == 0)
        {
            notes.Add("No frontline yet");
        }

        if (team.Count >= 4 && magic == 0)
        {
            notes.Add("All physical damage");
        }
        else if (team.Count >= 4 && physical == 0)
        {
            notes.Add("All magic damage");
        }

        return new TeamShape(frontline, magic, physical, team.Count(c => c.IsRanged), notes);
    }

    internal static double PopulationDelta(PlayRecord? record) =>
        record is null ? 0 : ((record.Wins + (0.5 * PopulationPrior)) / (record.Games + PopulationPrior) - 0.5) * 100;

    internal static double PersonalDelta(PlayRecord? record, double baseline) =>
        record is not { Games: > 0 } ? 0 : ((record.Wins + (baseline * PersonalPrior)) / (record.Games + PersonalPrior) - baseline) * 100 * PersonalWeight;

    internal static double Comfort(PlayRecord? record, int? mastery)
    {
        if (record is { Games: >= 3 })
        {
            return Math.Min(1.5, 0.5 * Math.Log2(record.Games / 1.5));
        }

        return mastery switch
        {
            >= 100_000 => 1.0,
            >= 30_000 => 0.6,
            >= 10_000 => 0.3,
            _ => 0,
        };
    }

    // The player's own usual win rate in the mode, pulled towards 50% when they've played little.
    private static double Baseline(IReadOnlyDictionary<int, PlayRecord>? personal)
    {
        if (personal is null)
        {
            return 0.5;
        }

        var games = personal.Values.Sum(r => r.Games);
        var wins = personal.Values.Sum(r => r.Wins);
        return (wins + 10.0) / (games + 20.0);
    }

    // What a reroll gives on average: the player's pool without the champions already on their team or the bench.
    private static double? RerollScore(SuggestionInput input, double myBaseline)
    {
        if ((input.Population is null && !InPoints(input)) || input.Pool is not { Count: > 0 } pool || input.Session.RerollsRemaining is not > 0)
        {
            return null;
        }

        var taken = input.Session.MyTeam.Select(m => m.ChampionId).Concat(input.Session.Bench).ToHashSet();
        var scores = pool
            .Where(id => !taken.Contains(id))
            .Select(id => InPoints(input) ? ExpectedOn(input, id) : 50 + PopulationDelta(input.Population?.GetValueOrDefault(id))
                + PersonalDelta(input.Personal?.GetValueOrDefault(id), myBaseline)
                + Comfort(input.Personal?.GetValueOrDefault(id), input.Personal is null ? input.Mastery?.GetValueOrDefault(id) : null))
            .ToList();

        return scores.Count == 0 ? null : Math.Round(scores.Average(), 2);
    }

    private static List<ChampionInfo> Others(SuggestionInput input, List<ChampSelectMember> teammates, int? withoutCell, int? plusChampion)
    {
        var others = teammates
            .Where(member => member.CellId != withoutCell)
            .Select(member => input.Champions.GetValueOrDefault(member.ChampionId))
            .OfType<ChampionInfo>()
            .ToList();

        if (plusChampion is > 0 && input.Champions.GetValueOrDefault(plusChampion.Value) is { } mine)
        {
            others.Add(mine);
        }

        return others;
    }

    private static bool InPoints(SuggestionInput input) => input.Expected is { Count: > 0 };

    // A champion the website doesn't know yet counts as an average one.
    private static double ExpectedOn(SuggestionInput input, int championId) =>
        input.Expected!.TryGetValue(championId, out var points) ? points : input.Expected.Values.Average();

    private static string? FirstGood(Candidate candidate) => candidate.Reasons.FirstOrDefault(r => r.Tone > 0)?.Text is { } text ? text + "." : null;

    private static string Name(SuggestionInput input, int championId) =>
        input.Champions.GetValueOrDefault(championId)?.Name ?? $"Champion {championId}";

    private static string Percent(double value) => value.ToString("0.#", CultureInfo.InvariantCulture) + "%";
}
