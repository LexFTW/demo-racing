using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Online;

/// <summary>
/// The deal with the board (preseason day 5). The manager picks the objective among those it accepts and may ask for one
/// condition: money now, a smaller fine, double or quits, or an extra challenge with its own prize. The board says yes
/// or no at once: a bolder objective makes it generous, a safer one stingy. With a yes the objective is fixed; after two
/// refusals it won't listen to more. Computer-run teams take the proposal as it is.
/// </summary>
public sealed partial class LocalGameApi
{
    public const int BoardAsks = 2;

    private static long Tidy(double money) => (long)Math.Round(money / 100_000) * 100_000;

    /// <summary>The objective's money with a condition.</summary>
    public static (int Place, long Advance, long Bonus, long Penalty) TermsWith(string objective, string condition)
    {
        var t = ObjectiveTerms(objective);
        return condition switch
        {
            BoardCondition.Money => (t.Place, t.Advance + 3_000_000, Tidy(t.Bonus * 0.75), t.Penalty),
            BoardCondition.Safety => (t.Place, t.Advance, Tidy(t.Bonus * 0.9), Tidy(t.Penalty * 0.5)),
            BoardCondition.Stake => (t.Place, t.Advance, Tidy(t.Bonus * 1.5), Math.Max(2_000_000, Tidy(t.Penalty * 1.6))),
            _ => t,
        };
    }

    /// <summary>The extra challenge the board would set with an objective: a driver high in the table, or races in the points.</summary>
    private (bool Driver, int Target, long Prize) ChallengeOf(LeagueResponse league, LeagueTeamResponse team, string objective)
    {
        int level = Math.Max(0, Array.IndexOf(BoardObjective.All, objective));
        long prize = new[] { 6_000_000, 4_500_000, 3_000_000, 2_000_000 }[level];
        if (Roll($"{team.Id}{league.SeasonNumber}challenge") < 0.5) return (true, new[] { 2, 5, 8, 12 }[level], prize);
        return (false, Math.Max(1, (int)Math.Ceiling(league.Calendar.Count * new[] { 0.9, 0.8, 0.65, 0.45 }[level])), prize);
    }

    private static string ChallengeText((bool Driver, int Target, long Prize) c) =>
        c.Driver ? $"Un piloto entre los {c.Target} primeros del Mundial" : $"Puntuar en {c.Target} Grandes Premios";

    private BoardTermsResponse TermsView(LeagueResponse league, LeagueTeamResponse team, string objective, string condition, SeasonResponse? season = null)
    {
        var t = TermsWith(objective, condition);
        var r = new BoardTermsResponse { Place = t.Place, Advance = t.Advance, Bonus = t.Bonus, Penalty = t.Penalty };
        if (condition != BoardCondition.Challenge) return r;
        var c = ChallengeOf(league, team, objective);
        (r.Challenge, r.ChallengePrize) = (ChallengeText(c), c.Prize);
        if (season is not { Races.Count: > 0 }) return r;
        if (c.Driver)
        {
            int best = season.Drivers.Where(d => d.TeamId == team.TeamId).Select(d => d.Position).DefaultIfEmpty(99).Min();
            (r.ChallengeMet, r.ChallengeProgress) = (best <= c.Target, best < 99 ? $"el mejor va {best}.º" : "");
        }
        else
        {
            int scored = season.Races.Count(x => x.Classification.Any(e => e.TeamId == team.TeamId && e.Points > 0));
            (r.ChallengeMet, r.ChallengeProgress) = (scored >= c.Target, $"{scored} de {c.Target}");
        }
        return r;
    }

    private static int AsksLeft(PreseasonPlan plan) =>
        plan.Proposed == null || plan.Condition != BoardCondition.None ? 0 : Math.Max(0, BoardAsks - plan.Refused.Count);

    /// <summary>How likely the board is to agree to a condition with the objective chosen now (%).</summary>
    private static int BoardChance(PreseasonPlan plan, string condition)
    {
        int bold = Array.IndexOf(BoardObjective.All, plan.Proposed) - Array.IndexOf(BoardObjective.All, plan.Objective);
        int chance = condition switch { BoardCondition.Stake => 90, BoardCondition.Challenge => 80, BoardCondition.Safety => 55, _ => 50 };
        return Math.Clamp(chance + (bold > 0 ? 30 : bold < 0 ? -30 : 0) - 15 * plan.Refused.Count, 5, 95);
    }

    private List<BoardConditionResponse> ConditionsView(LeagueResponse league, LeagueTeamResponse team, PreseasonPlan plan) =>
        // Without a fine there's nothing to make smaller.
        BoardCondition.All.Where(c => c != BoardCondition.Safety || ObjectiveTerms(plan.Objective).Penalty > 0 || plan.Refused.Contains(c)).Select(c => new BoardConditionResponse
        {
            Id = c, Chance = BoardChance(plan, c), Refused = plan.Refused.Contains(c), Terms = TermsView(league, team, plan.Objective, c),
            Name = c switch { BoardCondition.Money => "Más dinero ahora", BoardCondition.Safety => "Menos multa", BoardCondition.Stake => "Doble o nada", _ => "Un reto extra" },
            Text = c switch
            {
                BoardCondition.Money => "3 M $ más para desarrollo, a cambio de un premio menor",
                BoardCondition.Safety => "La mitad de multa si no se cumple, con algo menos de premio",
                BoardCondition.Stake => "Más premio si se cumple y más multa si no",
                _ => ChallengeText(ChallengeOf(league, team, plan.Objective)),
            },
        }).ToList();

    /// <summary>The manager asks; the board answers (null = answered, whatever it said).</summary>
    private ApiResult<PreseasonResponse>? AskBoard(LeagueResponse league, LeagueTeamResponse team, PreseasonPlan plan, string condition)
    {
        if (plan.Proposed == null) return Conflict<PreseasonResponse>("La junta se reúne el día 5");
        if (!BoardCondition.All.Contains(condition)) return Invalid<PreseasonResponse>("Condición desconocida");
        if (plan.Condition != BoardCondition.None) return Conflict<PreseasonResponse>("El trato con la junta ya está cerrado");
        if (plan.Refused.Contains(condition)) return Conflict<PreseasonResponse>("La junta ya ha dicho que no a eso");
        if (AsksLeft(plan) == 0) return Conflict<PreseasonResponse>("La junta no quiere oír más condiciones");
        // Fixed per season: changing the objective back and forth doesn't roll again.
        if (Roll($"{team.Id}{league.SeasonNumber}board{condition}") * 100 < BoardChance(plan, condition)) plan.Condition = condition;
        else plan.Refused.Add(condition);
        return null;
    }
}
