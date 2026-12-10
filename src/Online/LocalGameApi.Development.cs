using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// Car development on the on-device server (<see cref="CarDevelopment"/> has the rules): every team starts
/// with the same six parts on each car; designs take races to build and give one or two units, each fitted
/// to one car; parts wear and can break; the computer-run teams run their own factories.
/// </summary>
public sealed partial class LocalGameApi
{
    private List<CarPartResponse> PartsOf(string leagueTeamId) => _s.Parts.Where(p => p.LeagueTeamId == leagueTeamId).ToList();

    /// <summary>The starting parts (and, for leagues saved before development existed, on first use).</summary>
    private void EnsureParts(LeagueTeamResponse team)
    {
        if (_s.Parts.Any(p => p.LeagueTeamId == team.Id)) return;
        foreach (int slot in new[] { 1, 2 })
            foreach (var type in CarDevelopment.Parts)
                _s.Parts.Add(new CarPartResponse
                {
                    Id = NewId(), LeagueTeamId = team.Id, Type = type.ToString(), Name = $"{CarDevelopment.Name(type)} Mk1",
                    Generation = 1, Performance = 0, Reliability = CarDevelopment.StartingReliability, Condition = 1, FittedTo = slot,
                });
    }

    private static CarPartType TypeOf(CarPartResponse p) => Enum.Parse<CarPartType>(p.Type);

    private static CarDevelopment.FittedPart Fitted(CarPartResponse p) => new(TypeOf(p), p.Performance, p.Reliability, p.Condition);

    private static long Funds(LeagueTeamResponse t) => Math.Max(0, t.Finances.DevelopmentBudget) + Math.Max(0, t.Finances.Balance);

    /// <summary>Pays from the development budget first, then from the cash.</summary>
    private static void Spend(LeagueTeamResponse t, long amount)
    {
        long fromDev = Math.Min(amount, Math.Max(0, t.Finances.DevelopmentBudget));
        t.Finances.DevelopmentBudget -= fromDev;
        t.Finances.Balance -= amount - fromDev;
    }

    /// <summary>Department → the rating of the chief running it (0 = nobody).</summary>
    private Dictionary<string, int> Chiefs(LeagueTeamResponse team) => Online.Department.All.ToDictionary(d => d, d =>
        _s.Staff.Where(s => s.LeagueTeamId == team.Id && s.Role == StaffRole.DepartmentChief && s.Assignment?.Department == d)
            .Select(s => StaffOverall(s.Role, s.Stats)).DefaultIfEmpty(0).Max());

    private DevelopmentResponse DevelopmentOf(LeagueTeamResponse team)
    {
        EnsureParts(team);
        return new DevelopmentResponse
        {
            LeagueTeamId = team.Id,
            Funds = Funds(team),
            Parts = PartsOf(team.Id).OrderBy(p => p.FittedTo ?? 9).ThenBy(p => TypeOf(p)).ThenByDescending(p => p.Performance).ToList(),
            Projects = _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id).Select(p => p.Public).ToList(),
            Chiefs = Chiefs(team),
        };
    }

    private (LeagueResponse? League, LeagueTeamResponse? Team, ApiResult<DevelopmentResponse>? Error) DevTeam(string leagueId, string leagueTeamId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return (null, null, NotFound<DevelopmentResponse>("Liga"));
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId && t.LeagueId == leagueId);
        if (team == null) return (league, null, NotFound<DevelopmentResponse>("Equipo"));
        return (league, team, null);
    }

    public Task<ApiResult<List<LeagueCarResponse>>> GetLeagueCars(string leagueId)
    {
        if (_s.Leagues.All(l => l.Id != leagueId)) return Done(NotFound<List<LeagueCarResponse>>("Liga"));
        var cars = new List<LeagueCarResponse>();
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == leagueId))
        {
            EnsureParts(team);
            foreach (int slot in new[] { 1, 2 })
            {
                var parts = PartsOf(team.Id).Where(p => p.FittedTo == slot).ToList();
                cars.Add(new LeagueCarResponse
                {
                    LeagueTeamId = team.Id, TeamId = team.TeamId, Slot = slot, CarId = $"{team.TeamId}-{slot}", Parts = parts,
                    Stats = CarDevelopment.CarStats(parts.Select(Fitted)).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
                });
            }
        }
        return Done(ApiResult<List<LeagueCarResponse>>.Ok(cars));
    }

    public Task<ApiResult<DevelopmentResponse>> GetDevelopment(string leagueId, string leagueTeamId)
    {
        var (_, team, error) = DevTeam(leagueId, leagueTeamId);
        if (error != null) return Done(error);
        var r = DevelopmentOf(team!);
        Commit();
        return Done(ApiResult<DevelopmentResponse>.Ok(r));
    }

    public Task<ApiResult<DevelopmentResponse>> StartDesign(string leagueId, string leagueTeamId, DesignRequest req)
    {
        var (league, team, error) = DevTeam(leagueId, leagueTeamId);
        if (error != null) return Done(error);
        if (league!.Status is LeagueStatus.Waiting or LeagueStatus.Closed) return Done(Conflict<DevelopmentResponse>("La fábrica abre cuando empieza la liga"));
        if (!Enum.TryParse<CarPartType>(req.Type, out var type)) return Done(Invalid<DevelopmentResponse>("Pieza desconocida"));
        if (!Enum.TryParse<DesignApproach>(req.Approach, out var approach)) return Done(Invalid<DevelopmentResponse>("Enfoque desconocido"));
        int units = Math.Clamp(req.Units, 1, 2);
        var r = Design(team!, type, approach, units);
        if (r != null) return Done(Conflict<DevelopmentResponse>(r));
        Commit();
        Publish(leagueId, "DesignStarted", new { leagueTeamId, type = req.Type });
        return Done(ApiResult<DevelopmentResponse>.Ok(DevelopmentOf(team!)));
    }

    /// <summary>Starts a design (error message, or null when started).</summary>
    private string? Design(LeagueTeamResponse team, CarPartType type, DesignApproach approach, int units)
    {
        EnsureParts(team);
        var mine = _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id).ToList();
        if (mine.Count >= CarDevelopment.MaxProjects) return $"La fábrica ya tiene {CarDevelopment.MaxProjects} diseños en marcha";
        if (mine.Any(p => p.Public.Type == type.ToString())) return $"Ya hay un diseño de {CarDevelopment.Name(type).ToLowerInvariant()} en marcha";
        long cost = CarDevelopment.Cost(approach, units);
        if (Funds(team) < cost) return "No hay fondos suficientes para este diseño";
        int chief = Chiefs(team)[CarDevelopment.Department(type)];
        string id = NewId();
        var (gain, rel) = CarDevelopment.Outcome(approach, chief, Roll(id + "design"));
        var (min, max) = CarDevelopment.ExpectedGain(approach, chief);
        Spend(team, cost);
        _s.Projects.Add(new StoredProject
        {
            Gain = gain,
            Reliability = rel,
            Public = new DesignProjectResponse
            {
                Id = id, LeagueTeamId = team.Id, Type = type.ToString(), Approach = approach.ToString(), Units = units,
                RacesLeft = CarDevelopment.Spec(approach).Races, MinGain = min, MaxGain = max, Cost = cost,
            },
        });
        return null;
    }

    public Task<ApiResult<DevelopmentResponse>> FitPart(string leagueId, string leagueTeamId, string partId, int slot)
    {
        var (_, team, error) = DevTeam(leagueId, leagueTeamId);
        if (error != null) return Done(error);
        if (slot is not (1 or 2)) return Done(Invalid<DevelopmentResponse>("El coche debe ser el 1 o el 2"));
        var part = _s.Parts.FirstOrDefault(p => p.Id == partId && p.LeagueTeamId == leagueTeamId);
        if (part == null) return Done(NotFound<DevelopmentResponse>("Pieza"));
        Fit(team!, part, slot);
        Commit();
        return Done(ApiResult<DevelopmentResponse>.Ok(DevelopmentOf(team!)));
    }

    /// <summary>Fits a part to a car; the part it replaces goes to the store (and a part moved from the other car leaves it its replacement).</summary>
    private void Fit(LeagueTeamResponse team, CarPartResponse part, int slot)
    {
        if (part.FittedTo == slot) return;
        var current = PartsOf(team.Id).FirstOrDefault(p => p.Type == part.Type && p.FittedTo == slot);
        int? from = part.FittedTo;
        part.FittedTo = slot;
        if (current != null) current.FittedTo = from; // a swap between cars, or back to the store
    }

    public Task<ApiResult<DevelopmentResponse>> RepairPart(string leagueId, string leagueTeamId, string partId)
    {
        var (_, team, error) = DevTeam(leagueId, leagueTeamId);
        if (error != null) return Done(error);
        var part = _s.Parts.FirstOrDefault(p => p.Id == partId && p.LeagueTeamId == leagueTeamId);
        if (part == null) return Done(NotFound<DevelopmentResponse>("Pieza"));
        if (part.Condition >= 0.999) return Done(Conflict<DevelopmentResponse>("La pieza está como nueva"));
        if (Funds(team!) < CarDevelopment.RepairCost) return Done(Conflict<DevelopmentResponse>("No hay fondos para la reparación"));
        Spend(team!, CarDevelopment.RepairCost);
        part.Condition = 1;
        Commit();
        return Done(ApiResult<DevelopmentResponse>.Ok(DevelopmentOf(team!)));
    }

    /// <summary>
    /// After a race: fitted parts wear (a broken part is left badly damaged), projects move a race closer
    /// and finished designs are built; the computer-run teams fit their new parts, repair and design again.
    /// Returns the parts each team finished (league team id → part names).
    /// </summary>
    private Dictionary<string, List<string>> AdvanceFactories(string leagueId, IReadOnlyList<RaceEntry> classification)
    {
        var built = new Dictionary<string, List<string>>();
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == leagueId).ToList())
        {
            EnsureParts(team);
            foreach (var part in PartsOf(team.Id).Where(p => p.FittedTo != null))
            {
                part.Condition = Math.Max(0, part.Condition - CarDevelopment.WearPerRace(part.Reliability));
                var entry = classification.FirstOrDefault(e => e.TeamId == team.TeamId && e.CarId.EndsWith("-" + part.FittedTo));
                if (entry?.FailedPart == part.Type) part.Condition = Math.Min(part.Condition, 0.2);
            }
            foreach (var project in _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id).ToList())
            {
                if (--project.Public.RacesLeft > 0) continue;
                _s.Projects.Remove(project);
                var type = Enum.Parse<CarPartType>(project.Public.Type);
                var same = PartsOf(team.Id).Where(p => p.Type == project.Public.Type).ToList();
                int best = same.Select(p => p.Performance).DefaultIfEmpty(0).Max();
                int generation = same.Select(p => p.Generation).DefaultIfEmpty(1).Max() + 1;
                for (int u = 0; u < project.Public.Units; u++)
                    _s.Parts.Add(new CarPartResponse
                    {
                        Id = NewId(), LeagueTeamId = team.Id, Type = project.Public.Type, Name = $"{CarDevelopment.Name(type)} Mk{generation}",
                        Generation = generation, Performance = best + project.Gain, Reliability = project.Reliability, Condition = 1,
                    });
                (built.TryGetValue(team.Id, out var list) ? list : built[team.Id] = new()).Add($"{CarDevelopment.Name(type)} Mk{generation} (+{project.Gain})");
            }
            if (IsAiTeam(team)) RunAiFactory(team, leagueId);
        }
        return built;
    }

    /// <summary>A computer-run team: best parts on both cars, repairs what is badly worn, and keeps a design going.</summary>
    private void RunAiFactory(LeagueTeamResponse team, string leagueId)
    {
        foreach (var type in CarDevelopment.Parts)
        {
            var ranked = PartsOf(team.Id).Where(p => p.Type == type.ToString())
                .OrderByDescending(p => CarDevelopment.Effective(p.Performance, p.Condition)).ToList();
            for (int slot = 1; slot <= 2 && slot <= ranked.Count; slot++) Fit(team, ranked[slot - 1], slot);
        }
        foreach (var part in PartsOf(team.Id).Where(p => p.FittedTo != null && p.Condition < 0.4))
            if (Funds(team) > CarDevelopment.RepairCost * 10) { Spend(team, CarDevelopment.RepairCost); part.Condition = 1; }
        var best = CarDevelopment.Parts.ToDictionary(t => t, t => PartsOf(team.Id).Where(p => p.Type == t.ToString()).Select(p => p.Performance).DefaultIfEmpty(0).Max());
        var busy = _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id).Select(p => Enum.Parse<CarPartType>(p.Public.Type)).ToHashSet();
        if (busy.Count >= 1) return; // one project at a time for the AI
        int done = _s.Races.Count(r => r.LeagueId == leagueId);
        if (CarDevelopment.AiPick(best, busy, Funds(team), Roll(team.Id + "ai" + done)) is { } pick)
            Design(team, pick.Type, pick.Approach, pick.Units);
    }
}
