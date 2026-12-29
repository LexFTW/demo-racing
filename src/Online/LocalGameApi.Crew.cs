using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Simulation;

namespace DemoRacing.Online;

/// <summary>
/// The staff on race day and their weekend decisions: each car's race engineer and the team's pit crew
/// (<see cref="CarCrew"/>), the engineer's chemistry with his driver, the pit crew's training and tiredness,
/// and what the department chiefs work on (the current car or the next era's).
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>Races together for full chemistry between an engineer and his driver.</summary>
    public const int ChemistryRacesFull = 10;
    /// <summary>Free transition work a chief does per race for his department, at leadership 50.</summary>
    public const long FocusPrepPerRace = 1_500_000;

    private static List<string> TraitsOf(LeagueStaffMarketItemResponse s) => s.Traits = StaffTraits.For(s.Role, s.StaffId);

    private int Stat(LeagueStaffMarketItemResponse? s, string key) => s != null && s.Stats.TryGetValue(key, out var v) ? v : 50;

    private LeagueStaffMarketItemResponse? EngineerOf(LeagueTeamResponse team, int slot) =>
        _s.Staff.Where(s => s.LeagueTeamId == team.Id && s.Role == StaffRole.RaceEngineer && s.Assignment?.DriverSlot == slot)
            .OrderByDescending(s => StaffOverall(s.Role, s.Stats)).FirstOrDefault();

    private LeagueStaffMarketItemResponse? PitCrewOf(LeagueTeamResponse team) =>
        _s.Staff.Where(s => s.LeagueTeamId == team.Id && s.Role == StaffRole.PitCrew)
            .OrderByDescending(s => StaffOverall(s.Role, s.Stats)).FirstOrDefault();

    private IEnumerable<LeagueStaffMarketItemResponse> ChiefsOf(LeagueTeamResponse team) =>
        _s.Staff.Where(s => s.LeagueTeamId == team.Id && s.Role == StaffRole.DepartmentChief && s.Assignment?.Department != null);

    private bool HasTrait(LeagueStaffMarketItemResponse? s, string code) => s != null && TraitsOf(s).Contains(code);

    /// <summary>Chemistry 0-1 from the races an engineer and his current driver have done together.</summary>
    public static double Chemistry(int races, IReadOnlyCollection<string> traits) =>
        Math.Min(1, races * (traits.Contains("MOTIVADOR") ? 2 : traits.Contains("TESTARUDO") ? 0.5 : 1) / (double)ChemistryRacesFull);

    private string? DriverIn(LeagueTeamResponse team, int slot) => team.DriverIds.Count >= slot ? team.DriverIds[slot - 1] : null;

    /// <summary>A car's people on race day (no engineer or crew: an average stand-in, slightly worse).</summary>
    private CarCrew CrewOf(LeagueTeamResponse team, int slot)
    {
        var eng = EngineerOf(team, slot);
        var pit = PitCrewOf(team);
        double chemistry = eng != null && eng.ChemistryDriver == DriverIn(team, slot) ? Chemistry(eng.ChemistryRaces, TraitsOf(eng)) : 0;
        var traits = StaffTraits.Crew((eng != null ? TraitsOf(eng) : new()).Concat(pit != null ? TraitsOf(pit) : new()));
        int engDefault = eng == null ? 35 : 50, pitDefault = pit == null ? 35 : 50;
        return new CarCrew
        {
            Setup = eng != null ? Stat(eng, "setup") : engDefault,
            Strategy = eng != null ? Stat(eng, "strategy") : engDefault,
            Chemistry = chemistry,
            // A rested crew has lost a little rhythm.
            PitSpeed = (pit != null ? Stat(pit, "speed") : pitDefault) - (team.PitPlan == WeekendPlan.Rest ? 5 : 0),
            PitConsistency = pit != null ? Stat(pit, "consistency") : pitDefault,
            PitComposure = pit != null ? Stat(pit, "composure") : pitDefault,
            PitTeamwork = pit != null ? Stat(pit, "teamwork") : pitDefault,
            Fatigue = team.PitFatigue,
            Training = team.PitPlan == WeekendPlan.Train,
            Traits = traits,
        };
    }

    // ---------- Chiefs ----------

    /// <summary>How fast the parts of a department wear against an average chief's (1.3 for a poor one, 0.75 for the best).</summary>
    private double ChiefWear(LeagueTeamResponse team, string department)
    {
        var chief = ChiefsOf(team).Where(s => s.Assignment!.Department == department).OrderByDescending(s => StaffOverall(s.Role, s.Stats)).FirstOrDefault();
        if (chief == null) return 1.35;
        double f = 1.3 - 0.55 * Stat(chief, "reliability") / 100.0;
        return HasTrait(chief, "CUIDADOSO") ? f * 0.85 : f;
    }

    /// <summary>Designs the factory can run together: the facility's, plus one with an ambitious chief or a great leader.</summary>
    private int MaxProjectsOf(LeagueTeamResponse team)
    {
        var chiefs = ChiefsOf(team).ToList();
        bool extra = chiefs.Any(c => HasTrait(c, "AMBICIOSO")) || chiefs.Any(c => Stat(c, "leadership") >= 80);
        return Eras.MaxProjects(Level(team, Facility.Factory)) + (extra ? 1 : 0) + (Has(team, Facility.Factory, "LINE") ? 1 : 0);
    }

    /// <summary>A design's cost against the usual (a wasteful chief in the department: +20 %).</summary>
    private double DesignCostFactor(LeagueTeamResponse team, CarPartType type)
    {
        string dept = CarDevelopment.Department(type);
        return ChiefsOf(team).Any(c => c.Assignment!.Department == dept && HasTrait(c, "DERROCHADOR")) ? 1.2 : 1;
    }

    /// <summary>The factory's day for a team's designs: with the chiefs on next era's car, they move every other day.</summary>
    private bool DesignsMoveToday(LeagueTeamResponse team, LeagueResponse league)
    {
        if (team.ChiefFocus != WeekendPlan.NextEra || league.NextEraId == null) return true;
        return ++team.FocusDays % 2 == 0;
    }

    // ---------- Weekend decisions ----------

    /// <summary>The team's split of dry sets for the next Grand Prix (soft + medium + hard = <see cref="TyreAllocation.DrySets"/>).</summary>
    public Task<ApiResult<LeagueTeamResponse>> SetTyreAllocation(string leagueId, string leagueTeamId, TyreAllocationRequest req)
    {
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId && t.LeagueId == leagueId);
        if (team == null) return Done(NotFound<LeagueTeamResponse>("Equipo"));
        if (!TyreAllocation.Valid(req.Soft, req.Medium, req.Hard))
            return Done(Invalid<LeagueTeamResponse>($"Reparte exactamente {TyreAllocation.DrySets} juegos de seco"));
        team.TyreAllocation = new[] { req.Soft, req.Medium, req.Hard };
        Commit();
        Publish(leagueId, "WeekendPlanChanged", new { leagueTeamId });
        return Done(ApiResult<LeagueTeamResponse>.Ok(team));
    }

    public Task<ApiResult<LeagueTeamResponse>> SetWeekendPlan(string leagueId, string leagueTeamId, WeekendPlanRequest req)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId && t.LeagueId == leagueId);
        if (league == null || team == null) return Done(NotFound<LeagueTeamResponse>("Equipo"));
        if (req.PitPlan != null)
        {
            if (req.PitPlan is not (WeekendPlan.Normal or WeekendPlan.Train or WeekendPlan.Rest)) return Done(Invalid<LeagueTeamResponse>("Plan del pit crew no válido"));
            team.PitPlan = req.PitPlan;
        }
        if (req.ChiefFocus != null)
        {
            if (req.ChiefFocus is not (WeekendPlan.Current or WeekendPlan.NextEra)) return Done(Invalid<LeagueTeamResponse>("Enfoque no válido"));
            if (req.ChiefFocus == WeekendPlan.NextEra && league.NextEraId == null)
                return Done(Conflict<LeagueTeamResponse>("Todavía no se sabe cuál será la próxima era"));
            team.ChiefFocus = req.ChiefFocus;
        }
        Commit();
        Publish(leagueId, "WeekendPlanChanged", new { leagueTeamId });
        return Done(ApiResult<LeagueTeamResponse>.Ok(team));
    }

    /// <summary>A computer-run team decides its weekend: rests a tired crew, trains a fresh one now and then, and
    /// the bolder teams put their chiefs on the next car late in the season.</summary>
    private void AiWeekendPlan(LeagueTeamResponse team, LeagueResponse league, int round)
    {
        double r = Roll($"{team.Id}{league.SeasonNumber}{round}plan");
        team.PitPlan = team.PitFatigue > 0.5 ? WeekendPlan.Rest : team.PitFatigue < 0.2 && r < 0.35 ? WeekendPlan.Train : WeekendPlan.Normal;
        bool late = round > league.Calendar.Count * 2 / 3;
        team.ChiefFocus = league.NextEraId != null && late && Roll(team.Id + "ambition") > 0.5 ? WeekendPlan.NextEra : WeekendPlan.Current;
    }

    /// <summary>After a race: chemistry grows (or starts over with a new driver), the crew tires or recovers,
    /// and chiefs on the next era add free transition work.</summary>
    private void StaffAfterRace(LeagueResponse league, int round)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList())
        {
            foreach (int slot in new[] { 1, 2 })
            {
                if (EngineerOf(team, slot) is not { } eng || DriverIn(team, slot) is not { } driver) continue;
                if (eng.ChemistryDriver != driver) { eng.ChemistryDriver = driver; eng.ChemistryRaces = 0; }
                eng.ChemistryRaces++;
            }
            // The tyre split was for this Grand Prix: the next one gets the engineer's until the team chooses.
            team.TyreAllocation = null;
            var pit = PitCrewOf(team);
            double tire = HasTrait(pit, "INCANSABLE") ? 0.5 : 1;
            team.PitFatigue = Math.Clamp(team.PitPlan switch
            {
                WeekendPlan.Train => team.PitFatigue + 0.3 * tire,
                WeekendPlan.Rest => team.PitFatigue - 0.45,
                _ => team.PitFatigue - 0.15,
            }, 0, 1);
            if (team.ChiefFocus == WeekendPlan.NextEra && league.NextEraId != null)
                foreach (var chief in ChiefsOf(team))
                {
                    string dept = chief.Assignment!.Department!;
                    long amount = (long)(FocusPrepPerRace * Stat(chief, "leadership") / 50.0 * (HasTrait(chief, "VISIONARIO") ? 1.5 : 1));
                    team.Prep[dept] = Math.Min(Eras.MaxPrep, team.Prep.GetValueOrDefault(dept) + amount);
                }
            else if (league.NextEraId == null) team.ChiefFocus = WeekendPlan.Current;
            if (IsAiTeam(team)) AiWeekendPlan(team, league, round + 1);
        }
    }
}
