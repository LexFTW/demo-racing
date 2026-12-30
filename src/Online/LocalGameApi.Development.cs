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
        NewEraParts(team, EraOf(team.LeagueId), _ => 0);
    }

    /// <summary>A fresh car for an era: six Mk1 parts per car, each with the points its department prepared.</summary>
    private void NewEraParts(LeagueTeamResponse team, Era era, Func<string, int> points)
    {
        foreach (int slot in new[] { 1, 2 })
            foreach (var type in CarDevelopment.Parts)
                _s.Parts.Add(new CarPartResponse
                {
                    Id = NewId(), LeagueTeamId = team.Id, Type = type.ToString(), Name = $"{CarDevelopment.Name(type)} Mk1",
                    Generation = 1, Performance = points(CarDevelopment.Department(type)),
                    Reliability = Math.Clamp(CarDevelopment.StartingReliability + era.ReliabilityShift, 0.5, 0.98), Condition = 1, FittedTo = slot,
                });
    }

    private long CapOf(string leagueId) => _s.Leagues.FirstOrDefault(l => l.Id == leagueId) is { } l ? l.Rules.Cap(Eras.Get(l.EraId)) : 0;
    private Era EraOf(string leagueId) => Eras.Get(_s.Leagues.FirstOrDefault(l => l.Id == leagueId)?.EraId);

    private static int Level(LeagueTeamResponse t, Facility f) =>
        t.Facilities.TryGetValue(f.ToString(), out var l) ? l : Eras.StartLevel;

    private static Dictionary<string, int> Levels(LeagueTeamResponse t) =>
        Enum.GetValues<Facility>().ToDictionary(f => f.ToString(), f => Level(t, f));

    /// <summary>What the budget cap still allows this season (long.MaxValue without a cap).</summary>
    private long CapLeft(LeagueTeamResponse t) =>
        CapOf(t.LeagueId) is var cap && cap > 0 ? Math.Max(0, cap - t.SeasonSpent) : long.MaxValue;

    private long DesignCost(LeagueTeamResponse t, CarPartType type, DesignApproach a, int units) =>
        CarDevelopment.Cost(a, units, EraOf(t.LeagueId), Level(t, Facility.Factory), Specialties.CostFactor(CarDevelopment.Department(type), t.Specialties));

    private static bool Has(LeagueTeamResponse t, Facility f, string specialty) => Specialties.Has(t.Specialties, f, specialty);

    /// <summary>Another team of the league has a better part of this type.</summary>
    private bool Behind(LeagueTeamResponse team, CarPartType type)
    {
        int Best(LeagueTeamResponse t) => PartsOf(t.Id).Where(p => p.Type == type.ToString()).Select(p => p.Performance).DefaultIfEmpty(0).Max();
        int mine = Best(team);
        return _s.LeagueTeams.Any(t => t.LeagueId == team.LeagueId && t.Id != team.Id && Best(t) > mine);
    }

    private static CarPartType TypeOf(CarPartResponse p) => Enum.Parse<CarPartType>(p.Type);

    private static CarDevelopment.FittedPart Fitted(CarPartResponse p) => new(TypeOf(p), p.Performance, p.Reliability, p.Condition);

    private static long Funds(LeagueTeamResponse t) => Math.Max(0, t.Finances.DevelopmentBudget) + Math.Max(0, t.Finances.Balance);

    /// <summary>Pays from the development budget first, then from the cash; it counts towards the budget cap.</summary>
    private static void Spend(LeagueTeamResponse t, long amount)
    {
        long fromDev = Math.Min(amount, Math.Max(0, t.Finances.DevelopmentBudget));
        t.Finances.DevelopmentBudget -= fromDev;
        t.Finances.Balance -= amount - fromDev;
        t.SeasonSpent += amount;
    }

    /// <summary>Why the team can't spend <paramref name="amount"/> now (no funds or over the cap), or null.</summary>
    private string? CanSpend(LeagueTeamResponse t, long amount)
    {
        if (Funds(t) < amount) return "No hay fondos suficientes";
        if (CapLeft(t) < amount) return $"Supera el tope de gasto de la temporada ({Ui(CapOf(t.LeagueId))})";
        return null;
    }

    private static string Ui(long amount) => amount >= 1_000_000 ? $"{amount / 1_000_000.0:0.#} M $".Replace('.', ',') : $"{amount / 1000} K $";

    /// <summary>Department → the rating of the chief running it (0 = nobody).</summary>
    private Dictionary<string, int> Chiefs(LeagueTeamResponse team) => DemoRacing.Online.Department.All.ToDictionary(d => d, d =>
        _s.Staff.Where(s => s.LeagueTeamId == team.Id && s.Role == StaffRole.DepartmentChief && s.Assignment?.Department == d)
            .Select(s => StaffOverall(s.Role, ChiefStatsIn(s, d))).DefaultIfEmpty(0).Max());

    /// <summary>The team's department chiefs as designers.</summary>
    private List<CarDevelopment.Designer> Designers(LeagueTeamResponse team)
    {
        var catalog = StaffCatalog();
        return _s.Staff.Where(s => s.LeagueTeamId == team.Id && s.Role == StaffRole.DepartmentChief && s.Assignment?.Department != null)
            .OrderBy(s => Array.IndexOf(DemoRacing.Online.Department.All, s.Assignment!.Department))
            .Select(s =>
            {
                var c = catalog.FirstOrDefault(m => m.Id == s.StaffId);
                // In his specialty he works better; out of it, worse (ChiefStatsIn).
                var st = ChiefStatsIn(s, s.Assignment!.Department);
                return new CarDevelopment.Designer(s.Id, c != null ? $"{c.FirstName} {c.LastName}" : "Jefe", s.Assignment!.Department!,
                    st.GetValueOrDefault("design"), st.GetValueOrDefault("reliability"), st.GetValueOrDefault("innovation"), st.GetValueOrDefault("leadership"));
            }).ToList();
    }

    private DevelopmentResponse DevelopmentOf(LeagueTeamResponse team)
    {
        EnsureParts(team);
        var league = _s.Leagues.First(l => l.Id == team.LeagueId);
        var era = Eras.Get(league.EraId);
        return new DevelopmentResponse
        {
            LeagueTeamId = team.Id,
            Funds = Funds(team),
            Cash = team.Finances.Balance,
            Facilities = Levels(team),
            Specialties = new(team.Specialties),
            LastPlace = team.LastPlace,
            SponsorsPerRace = ContractsOf(team.Id).Sum(c => c.PerRace + c.Bonus / 2),
            Works = team.Works,
            SeasonSpent = team.SeasonSpent,
            BudgetCap = league.Rules.Cap(era),
            MaxProjects = MaxProjectsOf(team),
            TunnelHours = Math.Round(team.TunnelHours, 1),
            TunnelNext = Math.Round(TunnelGrantOf(team), 1),
            Prep = new Dictionary<string, long>(team.Prep),
            EraId = era.Id,
            NextEraId = league.NextEraId,
            Parts = PartsOf(team.Id).OrderBy(p => p.FittedTo ?? 9).ThenBy(p => TypeOf(p)).ThenByDescending(p => p.Performance).ToList(),
            Projects = _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id).Select(p => p.Public).ToList(),
            Chiefs = Chiefs(team),
            Designers = Designers(team).Select(d => new DesignerResponse
            {
                Id = d.Id, Name = d.Name, Department = d.Department, Design = d.Design, Reliability = d.Reliability,
                Innovation = d.Innovation, Leadership = d.Leadership,
                Overall = StaffOverall(StaffRole.DepartmentChief, new Dictionary<string, int> { ["design"] = d.Design, ["reliability"] = d.Reliability, ["innovation"] = d.Innovation, ["leadership"] = d.Leadership }),
            }).ToList(),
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
        Sync(leagueId);
        if (_s.Leagues.FirstOrDefault(l => l.Id == leagueId) is not { } lg) return Done(NotFound<List<LeagueCarResponse>>("Liga"));
        RunAiSponsors(lg);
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
                    SimulatorLevel = Level(team, Facility.Simulator),
                    Facilities = Levels(team),
                    Specialties = new(team.Specialties),
                    // With the team's concept for the season (points moved between straights and corners).
                    Stats = WithConcept(team, CarDevelopment.CarStats(parts.Select(Fitted))).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
                    Sponsors = ContractsOf(team.Id).ToDictionary(c => c.Slot, c => c.SponsorId),
                    Livery = team.Livery,
                    Crew = CrewOf(team, slot),
                    TyreAllocation = team.TyreAllocation,
                    FuelEfficiency = SupplierOf(team).Efficiency * IssueFactor(team, i => i.Fuel),
                    PowerUnitCare = SupplierOf(team).Reliability,
                    TyreWear = IssueFactor(team, i => i.TyreWear),
                    Breakdowns = IssueFactor(team, i => i.Breakdowns),
                });
            }
        }
        return Done(ApiResult<List<LeagueCarResponse>>.Ok(cars));
    }

    public Task<ApiResult<DevelopmentResponse>> GetDevelopment(string leagueId, string leagueTeamId)
    {
        Sync(leagueId);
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
        Dictionary<string, CarDevelopment.DesignFocus>? focus = null;
        if (req.Focus != null)
        {
            focus = new();
            foreach (var (id, f) in req.Focus)
                if (Enum.TryParse<CarDevelopment.DesignFocus>(f, out var df)) focus[id] = df;
                else return Done(Invalid<DevelopmentResponse>("Enfoque de diseñador desconocido"));
        }
        var r = Design(team!, type, approach, units, focus, req.LeadId, req.TunnelHours);
        if (r != null) return Done(Conflict<DevelopmentResponse>(r));
        Commit();
        Publish(leagueId, "DesignStarted", new { leagueTeamId, type = req.Type });
        return Done(ApiResult<DevelopmentResponse>.Ok(DevelopmentOf(team!)));
    }

    /// <summary>Starts a design (error message, or null when started).</summary>
    private string? Design(LeagueTeamResponse team, CarPartType type, DesignApproach approach, int units,
        IReadOnlyDictionary<string, CarDevelopment.DesignFocus>? focus = null, string? leadId = null, int tunnelHours = 0)
    {
        if (tunnelHours < 0 || tunnelHours > CarDevelopment.TunnelMaxPerDesign) return $"Entre 0 y {CarDevelopment.TunnelMaxPerDesign} horas de túnel por diseño";
        if (tunnelHours > 0 && !CarDevelopment.UsesTunnel(type)) return "El túnel de viento solo sirve para los alerones";
        if (tunnelHours > team.TunnelHours + 1e-9) return $"Solo te quedan {team.TunnelHours:0} horas de túnel";
        EnsureParts(team);
        var mine = _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id).ToList();
        int maxProjects = MaxProjectsOf(team);
        if (mine.Count >= maxProjects) return $"La fábrica ya tiene {maxProjects} diseños en marcha";
        if (mine.Any(p => p.Public.Type == type.ToString())) return $"Ya hay un diseño de {CarDevelopment.Name(type).ToLowerInvariant()} en marcha";
        long cost = (long)Math.Round(DesignCost(team, type, approach, units) * DesignCostFactor(team, type));
        if (CanSpend(team, cost) is { } why) return why;
        var era = EraOf(team.LeagueId);
        var designers = Designers(team);
        var auto = CarDevelopment.AutoPlan(type, designers);
        var plan = designers.ToDictionary(d => d.Id, d => focus != null && focus.TryGetValue(d.Id, out var f) ? f : auto.Focus[d.Id]);
        if (leadId != null && designers.All(d => d.Id != leadId)) return "Ese diseñador no está en tu equipo técnico";
        string? lead = leadId ?? auto.Lead;
        var forecast = CarDevelopment.WithTunnel(CarDevelopment.Forecast(type, approach, designers, plan, lead, era, Level(team, Eras.For(CarDevelopment.Department(type)))),
            tunnelHours, Level(team, Facility.WindTunnel));
        string dept = CarDevelopment.Department(type);
        forecast = Specialties.Apply(forecast, dept, team.Specialties, Behind(team, type));
        string id = NewId();
        var (gain, rel) = CarDevelopment.Outcome(forecast, Roll(id + "design"));
        Spend(team, cost);
        team.TunnelHours -= tunnelHours;
        _s.Projects.Add(new StoredProject
        {
            Gain = gain,
            Reliability = rel,
            Public = new DesignProjectResponse
            {
                Id = id, LeagueTeamId = team.Id, Type = type.ToString(), Approach = approach.ToString(), Units = units,
                DaysLeft = Specialties.Days(CarDevelopment.Spec(approach).Days, dept, team.Specialties), MinGain = forecast.MinGain, MaxGain = forecast.MaxGain, Cost = cost,
                Reliability = forecast.Reliability, Better = forecast.Better, Worse = forecast.Worse,
                LeadName = designers.FirstOrDefault(d => d.Id == lead)?.Name,
                TunnelHours = tunnelHours,
            },
        });
        return null;
    }

    /// <summary>The tunnel hours the next Grand Prix gives this team (by its place in the constructors').</summary>
    private double TunnelGrantOf(LeagueTeamResponse team)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == team.LeagueId);
        if (league == null) return CarDevelopment.TunnelBase;
        var table = BuildSeason(league).Teams;
        bool raced = RacesOf(league.Id).Any(r => r.Season == league.SeasonNumber);
        int place = raced ? table.FirstOrDefault(t => t.Id == team.TeamId)?.Position ?? 0 : 0;
        return league.Rules.TunnelGrant(place, table.Count) * (Has(team, Facility.WindTunnel, "HOURS") ? 1.3 : 1);
    }

    /// <summary>After each Grand Prix every team gets its tunnel hours (the leaders fewer, the last more), up to the bank's limit.</summary>
    private void GrantTunnelHours(LeagueResponse league)
    {
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id))
            team.TunnelHours = Math.Min(CarDevelopment.TunnelBank, team.TunnelHours + TunnelGrantOf(team));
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
        if (CanSpend(team!, Specialties.RepairCost(team!.Specialties)) is { } why) return Done(Conflict<DevelopmentResponse>(why));
        Spend(team!, Specialties.RepairCost(team!.Specialties));
        part.Condition = 1;
        Commit();
        return Done(ApiResult<DevelopmentResponse>.Ok(DevelopmentOf(team!)));
    }

    /// <summary>After a race: fitted parts wear (a broken part is left badly damaged).</summary>
    private Dictionary<string, List<string>> AdvanceFactories(string leagueId, IReadOnlyList<RaceEntry> classification)
    {
        var built = new Dictionary<string, List<string>>();
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == leagueId).ToList())
        {
            EnsureParts(team);
            foreach (var part in PartsOf(team.Id).Where(p => p.FittedTo != null))
            {
                part.Condition = Math.Max(0, part.Condition - CarDevelopment.WearPerRace(part.Reliability, EraOf(leagueId)) * Eras.TestTrackWear(Level(team, Facility.TestTrack), EraOf(leagueId))
                    * Specialties.PartWear(CarDevelopment.Department(Enum.Parse<CarPartType>(part.Type)), team.Specialties)
                    * ChiefWear(team, CarDevelopment.Department(Enum.Parse<CarPartType>(part.Type))));
                var entry = classification.FirstOrDefault(e => e.TeamId == team.TeamId && e.CarId.EndsWith("-" + part.FittedTo));
                if (entry?.FailedPart == part.Type) part.Condition = Math.Min(part.Condition, 0.2);
            }
            // Designs, works and the AI factories move by days (LocalGameApi.Time).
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
        long repair = Specialties.RepairCost(team.Specialties);
        foreach (var part in PartsOf(team.Id).Where(p => p.FittedTo != null && p.Condition < 0.4))
            if (Funds(team) > repair * 10 && CanSpend(team, repair) == null) { Spend(team, repair); part.Condition = 1; }
        AiFacilities(team);
        AiPrep(team);
        var best = CarDevelopment.Parts.ToDictionary(t => t, t => PartsOf(team.Id).Where(p => p.Type == t.ToString()).Select(p => p.Performance).DefaultIfEmpty(0).Max());
        var busy = _s.Projects.Where(p => p.Public.LeagueTeamId == team.Id).Select(p => Enum.Parse<CarPartType>(p.Public.Type)).ToHashSet();
        // Each AI team has its own character: how bold its designs are and how hard it pushes the factory.
        double risk = Roll(team.Id + "risk"), ambition = Roll(team.Id + "ambition");
        int wanted = ambition > 0.55 ? 2 : 1;
        if (busy.Count >= Math.Min(wanted, MaxProjectsOf(team))) return;
        int done = _s.Races.Count(r => r.LeagueId == leagueId);
        long budget = Math.Min(Funds(team), CapLeft(team));
        if (CarDevelopment.AiPick(best, busy, budget, Roll(team.Id + "ai" + done + busy.Count), a => DesignCost(team, CarPartType.Engine, a, 2), risk) is { } pick)
        {
            // The wings go through the tunnel with what the bank allows (in steps of five hours).
            int hours = CarDevelopment.UsesTunnel(pick.Type) ? (int)Math.Min(20, team.TunnelHours) / CarDevelopment.TunnelStep * CarDevelopment.TunnelStep : 0;
            Design(team, pick.Type, pick.Approach, pick.Units, tunnelHours: hours);
        }
    }

    // ---------- Facilities ----------

    public Task<ApiResult<DevelopmentResponse>> UpgradeFacility(string leagueId, string leagueTeamId, string facility)
    {
        var (league, team, error) = DevTeam(leagueId, leagueTeamId);
        if (error != null) return Done(error);
        if (!Enum.TryParse<Facility>(facility, out var f)) return Done(Invalid<DevelopmentResponse>("Instalación desconocida"));
        if (league!.Status == LeagueStatus.Waiting) return Done(Conflict<DevelopmentResponse>("Las obras empiezan cuando arranca la liga"));
        if (Upgrade(team!, f) is { } why) return Done(Conflict<DevelopmentResponse>(why));
        Commit();
        return Done(ApiResult<DevelopmentResponse>.Ok(DevelopmentOf(team!)));
    }

    /// <summary>Starts the works to raise a facility a level (paid from the cash, outside the budget cap).</summary>
    private string? Upgrade(LeagueTeamResponse team, Facility f)
    {
        if (team.Works != null) return $"Ya hay obras en marcha: {Eras.Name(Enum.Parse<Facility>(team.Works.Facility)).ToLowerInvariant()}";
        int level = Level(team, f);
        if (level >= Eras.MaxLevel) return "La instalación ya está al máximo nivel";
        long cost = Eras.UpgradeCost(level, team.LastPlace);
        if (team.Finances.Balance < cost) return "No hay caja suficiente para las obras";
        team.Finances.Balance -= cost;
        team.Works = new FacilityWorks { Facility = f.ToString(), TargetLevel = level + 1, DaysLeft = Eras.UpgradeDays(level) };
        return null;
    }

    public Task<ApiResult<DevelopmentResponse>> ChooseSpecialty(string leagueId, string leagueTeamId, string facility, SpecialtyRequest req)
    {
        var (_, team, error) = DevTeam(leagueId, leagueTeamId);
        if (error != null) return Done(error);
        if (!Enum.TryParse<Facility>(facility, out var f)) return Done(Invalid<DevelopmentResponse>("Instalación desconocida"));
        if (Specialise(team!, f, req.Tier, req.Id) is { } why) return Done(Conflict<DevelopmentResponse>(why));
        Commit();
        return Done(ApiResult<DevelopmentResponse>.Ok(DevelopmentOf(team!)));
    }

    /// <summary>The first choice is free and at once; changing it is paid, with a week of works.</summary>
    private string? Specialise(LeagueTeamResponse team, Facility f, int tier, string id)
    {
        if (Specialties.For(f, tier).All(s => s.Id != id)) return "Esa especialidad no existe";
        if (Level(team, f) < tier) return $"Se elige al llegar al nivel {tier}";
        string key = Specialties.Key(f, tier);
        if (!team.Specialties.TryGetValue(key, out var now)) { team.Specialties[key] = id; return null; }
        if (now == id) return "Ya es su especialidad";
        if (team.Works != null) return "Ya hay obras en marcha: espera a que terminen";
        long cost = Specialties.ChangeCost(tier);
        if (team.Finances.Balance < cost) return "No hay caja suficiente para el cambio";
        team.Finances.Balance -= cost;
        team.Works = new FacilityWorks { Facility = f.ToString(), TargetLevel = Level(team, f), DaysLeft = Specialties.ChangeDays, Tier = tier, Specialty = id };
        return null;
    }

    /// <summary>Upkeep of all the team's facilities per race.</summary>
    private static long Upkeep(LeagueTeamResponse t) => Enum.GetValues<Facility>().Sum(f => Eras.Upkeep(Level(t, f)));

    /// <summary>
    /// A computer-run team's base: each has its own idea of what a team needs, so they don't all end up alike, and
    /// the era counts too. It builds when the cash allows, keeping a reserve.
    /// </summary>
    private void AiFacilities(LeagueTeamResponse team)
    {
        foreach (var f in Enum.GetValues<Facility>())
            while (Specialties.Pending(team.Specialties, f, Level(team, f)) is { } tier)
            {
                var options = Specialties.For(f, tier).ToList();
                team.Specialties[Specialties.Key(f, tier)] = options[(int)(Roll($"{team.Id}{f}{tier}") * options.Count)].Id;
            }
        if (team.Works != null) return;
        var era = EraOf(team.LeagueId);
        var pick = Enum.GetValues<Facility>().Where(f => Level(team, f) < Eras.MaxLevel)
            .OrderByDescending(f => era.Impact(f) * (0.4 + 1.6 * Roll(team.Id + f)) / Math.Pow(Level(team, f), 0.8)).Cast<Facility?>().FirstOrDefault();
        if (pick is { } p && team.Finances.Balance > Eras.UpgradeCost(Level(team, p), team.LastPlace) + 6_000_000) Upgrade(team, p);
    }

    // ---------- Leagues saved with the twelve old buildings ----------

    private static readonly (string Old, Facility Into)[] Merged = { ("Hospitality", Facility.Offices), ("Medical", Facility.Simulator), ("Scouting", Facility.DataCentre) };

    /// <summary>Two buildings that are now one keep the higher level, and what the other cost comes back.</summary>
    private void EnsureHeadquarters()
    {
        static long OldCost(int level) => (long)Math.Round(3_000_000 * Math.Pow(level + 1, 1.4) / 100_000) * 100_000;
        foreach (var team in _s.LeagueTeams)
        {
            long back = 0;
            foreach (var (old, into) in Merged)
            {
                if (team.Works?.Facility == old) { back += OldCost(team.Works.TargetLevel - 1); team.Works = null; }
                if (!team.Facilities.Remove(old, out int level)) continue;
                int kept = Level(team, into), lower = Math.Min(kept, level);
                team.Facilities[into.ToString()] = Math.Max(kept, level);
                for (int l = 1; l < lower; l++) back += OldCost(l);
            }
            if (back == 0) continue;
            team.Finances.Balance += back;
            Notify(team, "hq", "Obras de la sede", "La sede se reorganiza",
                $"De doce edificios pasamos a nueve: Hospitality se une a Comercial, el Centro de rendimiento al Centro de pilotos y los Ojeadores al Centro de datos. Cada uno conserva el nivel más alto y recuperas {Ui(back)} de las obras repetidas. Además, los edificios de nivel 3 y 5 ya pueden elegir especialidad.", "facilities");
        }
    }

    // ---------- Transition to the next era ----------

    public Task<ApiResult<DevelopmentResponse>> InvestPrep(string leagueId, string leagueTeamId, PrepRequest req)
    {
        var (league, team, error) = DevTeam(leagueId, leagueTeamId);
        if (error != null) return Done(error);
        if (league!.NextEraId == null) return Done(Conflict<DevelopmentResponse>("Todavía no se ha votado la próxima era"));
        if (!CarDevelopment.Parts.Select(CarDevelopment.Department).Contains(req.Department)) return Done(Invalid<DevelopmentResponse>("Departamento desconocido"));
        if (Prep(team!, req.Department, req.Amount) is { } why) return Done(Conflict<DevelopmentResponse>(why));
        Commit();
        return Done(ApiResult<DevelopmentResponse>.Ok(DevelopmentOf(team!)));
    }

    private string? Prep(LeagueTeamResponse team, string department, long amount)
    {
        long done = team.Prep.GetValueOrDefault(department);
        amount = Math.Min(amount, Eras.MaxPrep - done);
        if (amount <= 0) return "Ese departamento ya ha invertido el máximo en la transición";
        if (CanSpend(team, amount) is { } why) return why;
        Spend(team, amount);
        team.Prep[department] = done + amount;
        return null;
    }

    /// <summary>AI: once the next era is known, puts a little into the departments that era rewards most.</summary>
    private void AiPrep(LeagueTeamResponse team)
    {
        var league = _s.Leagues.First(l => l.Id == team.LeagueId);
        if (league.NextEraId == null) return;
        var next = Eras.Get(league.NextEraId);
        // The bolder teams bet on the new car earlier and harder (some barely prepare).
        double ambition = Roll(team.Id + "ambition");
        var dept = new[] { "AERO", "POWERTRAIN", "CHASSIS" }
            .OrderByDescending(d => next.Gain(d) + Roll(team.Id + d) * 0.4 - team.Prep.GetValueOrDefault(d) / 30_000_000.0).First();
        long amount = (long)Math.Round(1_000_000 + ambition * 5_000_000);
        if (Funds(team) > 10_000_000 + amount && ambition > 0.2) Prep(team, dept, amount);
    }
}
