using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace DemoRacing.Online;

public sealed partial class LocalGameApi
{
    // ---------- Staff catalog (deterministic, the same in every league) ----------

    private static readonly string[] StaffFirst =
    {
        "Gianpiero", "Hannah", "Peter", "Bernadette", "Xavi", "Laura", "Simone", "Andy", "Ruth", "Hiroshi",
        "Marta", "Tom", "Inés", "Pierre", "Jock", "Claire", "Rob", "Paola", "Ben", "Lena", "Diego", "Mia", "Karl", "Nuno",
    };
    private static readonly string[] StaffLast =
    {
        "Lambiase", "Schmitz", "Bonnington", "Collins", "Marcos", "Ruiz", "Resta", "Stevenson", "Buscombe", "Komatsu",
        "Vidal", "Dunne", "Sáez", "Waché", "Clear", "Fontaine", "Marshall", "Bianchi", "Hodgkin", "Weber", "Castro", "Lund", "Brenner", "Sousa",
    };
    private static readonly (string Code, string Name)[] StaffCountries =
    {
        ("GB", "Reino Unido"), ("IT", "Italia"), ("ES", "España"), ("DE", "Alemania"), ("FR", "Francia"),
        ("JP", "Japón"), ("NL", "Países Bajos"), ("AU", "Australia"), ("BR", "Brasil"), ("US", "Estados Unidos"), ("PT", "Portugal"),
    };

    public const int StaffPerRole = 24;

    /// <summary>
    /// How many of each role the market holds: enough for every team to fill all its seats with plenty left
    /// to choose from (the AI hires a chief for each of the three departments).
    /// </summary>
    public static int CatalogSize(string role) => role == StaffRole.DepartmentChief ? StaffPerRole * 2 : StaffPerRole;

    private static List<StaffMemberResponse>? _catalog;

    public static List<StaffMemberResponse> StaffCatalog()
    {
        if (_catalog != null) return _catalog;
        var list = new List<StaffMemberResponse>();
        foreach (var role in StaffRole.All)
        {
            for (int i = 0; i < CatalogSize(role); i++)
            {
                string key = $"{role}-{i}";
                var c = StaffCountries[(int)(Roll(key + "c") * StaffCountries.Length)];
                // A spread of talent: a few stars, most mid-table.
                double tier = Roll(key + "t");
                int baseLevel = 42 + (int)(Math.Pow(tier, 1.6) * 46);
                var stats = new Dictionary<string, int>();
                var potential = new Dictionary<string, int>();
                foreach (var stat in StatOrder[role])
                {
                    int v = Math.Clamp(baseLevel + (int)((Roll(key + stat) - 0.5) * 22), 20, 99);
                    stats[stat] = v;
                    potential[stat] = Math.Min(99, v + (int)(Roll(key + stat + "p") * 14));
                }
                int year = 1962 + (int)(Roll(key + "y") * 38);
                list.Add(new StaffMemberResponse
                {
                    Id = $"staff-{role.ToLowerInvariant()}-{i:D2}",
                    FirstName = StaffFirst[(int)(Roll(key + "f") * StaffFirst.Length)],
                    LastName = StaffLast[(int)(Roll(key + "l") * StaffLast.Length)],
                    Country = new Country { Code = c.Code, Name = c.Name },
                    DateOfBirth = $"{year}-{1 + (int)(Roll(key + "m") * 12):D2}-{1 + (int)(Roll(key + "d") * 28):D2}",
                    Role = role,
                    BaseStats = stats,
                    PotentialBaseStats = potential,
                });
            }
        }
        return _catalog = list;
    }

    public Task<ApiResult<List<StaffMemberResponse>>> GetStaffCatalog() => Done(ApiResult<List<StaffMemberResponse>>.Ok(StaffCatalog()));

    public Task<ApiResult<List<LeagueStaffMarketItemResponse>>> GetStaffMarket(string leagueId) =>
        Done(_s.Leagues.Any(l => l.Id == leagueId)
            ? ApiResult<List<LeagueStaffMarketItemResponse>>.Ok(_s.Staff.Where(x => x.LeagueId == leagueId).Select(x => { TraitsOf(x); return x; }).ToList())
            : NotFound<List<LeagueStaffMarketItemResponse>>("Liga"));

    public Task<ApiResult<List<LeagueStaffMarketItemResponse>>> GenerateStaff(string leagueId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return Done(NotFound<List<LeagueStaffMarketItemResponse>>("Liga"));
        SeedLeagueStaff(league);
        Commit();
        return GetStaffMarket(leagueId);
    }

    /// <summary>
    /// Instantiates the catalog in the league and gives each computer-run team a starting crew
    /// (one engineer, one department chief, one pit crew), so the market shows rivals' staff.
    /// </summary>
    private void SeedLeagueStaff(LeagueResponse league)
    {
        if (_s.Staff.Any(x => x.LeagueId == league.Id)) return;
        foreach (var m in StaffCatalog())
            _s.Staff.Add(new LeagueStaffMarketItemResponse
            {
                Id = NewId(),
                StaffId = m.Id,
                LeagueId = league.Id,
                Role = m.Role,
                Stats = new Dictionary<string, int>(m.BaseStats),
                PotentialStats = new Dictionary<string, int>(m.PotentialBaseStats),
                Form = m.BaseStats.Keys.ToDictionary(k => k, _ => 0),
            });

        var pool = _s.Staff.Where(x => x.LeagueId == league.Id).ToList();
        foreach (var team in _s.LeagueTeams.Where(t => t.LeagueId == league.Id && IsAiTeam(t)))
        {
            foreach (var role in StaffRole.All)
            {
                // A chief for each department (they design the parts together); one of each other role.
                var jobs = role == StaffRole.DepartmentChief
                    ? Department.All.Select(StaffAssignment.ForDepartment).ToList()
                    : new List<StaffAssignment> { StaffAssignment.ForDriver(1) };
                foreach (var job in jobs)
                {
                    // Better cars attract better staff: pick from the free pool by a team-specific roll.
                    var free = pool.Where(x => x.Role == role && x.LeagueTeamId == null)
                        .OrderBy(x => Roll(team.Id + x.StaffId)).ToList();
                    if (free.Count == 0) break;
                    var pick = free[0];
                    long salary = SuggestedWeeklySalary(StaffOverall(role, pick.Stats));
                    if (team.Finances.StaffPayroll.Remaining < salary) break;
                    Sign(team, pick, salary, 2, job);
                }
            }
        }
    }

    private static void Sign(LeagueTeamResponse team, LeagueStaffMarketItemResponse staff, long salary, int seasons, StaffAssignment assignment)
    {
        staff.LeagueTeamId = team.Id;
        // Signed: the contest for him is over; when he is free again it is a new one.
        staff.Signings++;
        staff.Contract = new StaffContract { Salary = salary, Seasons = seasons };
        staff.Assignment = assignment;
        if (!team.StaffIds.Contains(staff.Id)) team.StaffIds.Add(staff.Id);
        team.Finances.StaffPayroll.Committed += salary;
    }

    private ApiResult<(LeagueResponse League, LeagueTeamResponse Team)> TeamOf(string leagueId, string leagueTeamId)
    {
        var league = _s.Leagues.FirstOrDefault(l => l.Id == leagueId);
        if (league == null) return NotFound<(LeagueResponse, LeagueTeamResponse)>("Liga");
        var team = _s.LeagueTeams.FirstOrDefault(t => t.Id == leagueTeamId && t.LeagueId == leagueId);
        if (team == null) return NotFound<(LeagueResponse, LeagueTeamResponse)>("Equipo");
        return ApiResult<(LeagueResponse, LeagueTeamResponse)>.Ok((league, team));
    }

    public Task<ApiResult<StaffChangeResponse>> FireStaff(string leagueId, string leagueTeamId, string leagueStaffId)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return Done(ApiResult<StaffChangeResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus));
        var team = t.Value.Team;
        var staff = _s.Staff.FirstOrDefault(x => x.Id == leagueStaffId && x.LeagueId == leagueId);
        if (staff == null) return Done(NotFound<StaffChangeResponse>("Miembro del personal"));
        if (staff.LeagueTeamId != leagueTeamId) return Done(Conflict<StaffChangeResponse>("Ese miembro no pertenece a tu equipo"));
        team.Finances.StaffPayroll.Committed = Math.Max(0, team.Finances.StaffPayroll.Committed - (staff.Contract?.Salary ?? 0));
        team.StaffIds.Remove(staff.Id);
        staff.LeagueTeamId = null;
        staff.Contract = null;
        staff.Assignment = null;
        // A fired member won't talk to you again about a contract this season.
        foreach (var n in _s.Negotiations.Where(n => n.LeagueStaffId == staff.Id)) n.Status = "REJECTED";
        Commit();
        Publish(leagueId, "StaffFired", new { leagueTeamId, leagueStaffId });
        return Done(ApiResult<StaffChangeResponse>.Ok(new StaffChangeResponse { Staff = staff, LeagueTeam = team }));
    }

    public Task<ApiResult<StaffNegotiationResponse>> OpenNegotiation(string leagueId, string leagueTeamId, string leagueStaffId)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return Done(ApiResult<StaffNegotiationResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus));
        var staff = _s.Staff.FirstOrDefault(x => x.Id == leagueStaffId && x.LeagueId == leagueId);
        if (staff == null) return Done(NotFound<StaffNegotiationResponse>("Miembro del personal"));
        if (staff.LeagueTeamId != null) return Done(Conflict<StaffNegotiationResponse>("Ese miembro ya tiene equipo"));
        // Who negotiates first: the «Cronómetro a ciegas» (exclusive turns).
        if (StaffGate(t.Value.Team, staff) is { } gate) return Done(ApiResult<StaffNegotiationResponse>.Fail(gate.Name, gate.Message, gate.HttpStatus));
        var existing = _s.Negotiations.FirstOrDefault(n => n.LeagueTeamId == leagueTeamId && n.LeagueStaffId == leagueStaffId);
        if (existing != null)
        {
            if (existing.Status == "REJECTED") return Done(Conflict<StaffNegotiationResponse>("Rompió las negociaciones con tu equipo"));
            if (existing.Status == "OPEN")
            {
                existing.ContestId = staff.ContestId;
                return Done(ApiResult<StaffNegotiationResponse>.Ok(existing));
            }
            _s.Negotiations.Remove(existing);
        }
        int overall = StaffOverall(staff.Role, staff.Stats);
        string key = leagueTeamId + staff.Id;
        long expected = (long)Math.Round(SuggestedWeeklySalary(overall) * (0.95 + Roll(key + "s") * 0.3) / 5000.0) * 5000;
        var negotiation = new StaffNegotiationResponse
        {
            Id = NewId(),
            LeagueId = leagueId,
            LeagueTeamId = leagueTeamId,
            LeagueStaffId = staff.Id,
            ContestId = staff.ContestId,
            Status = "OPEN",
            Patience = NegotiationPatience,
            Expectation = new StaffExpectation
            {
                BaseWeeklySalary = expected,
                PreferredSeasons = 1 + (int)(Roll(key + "y") * 3),
                PreferredAssignment = staff.Role == StaffRole.DepartmentChief
                    ? StaffAssignment.ForDepartment(Department.All[(int)(Roll(key + "a") * 3)])
                    : StaffAssignment.ForDriver(1 + (int)(Roll(key + "a") * 2)),
            },
        };
        _s.Negotiations.Add(negotiation);
        Commit();
        return Done(ApiResult<StaffNegotiationResponse>.Ok(negotiation));
    }

    /// <summary>
    /// 0-100: salary is worth 70 (nothing at 70% of the expectation or below, everything at 100%),
    /// the contract length 15 (8 if one season off) and the role 15 (5 if not the preferred one).
    /// </summary>
    public static int ProposalScore(StaffExpectation e, ProposalRequest p)
    {
        double ratio = e.BaseWeeklySalary <= 0 ? 1 : (double)p.Salary / e.BaseWeeklySalary;
        double salary = 70 * Math.Clamp((ratio - 0.7) / 0.3, 0, 1);
        int diff = Math.Abs(p.Seasons - e.PreferredSeasons);
        double seasons = diff == 0 ? 15 : diff == 1 ? 8 : 0;
        double role = e.PreferredAssignment == null || e.PreferredAssignment.SameSlot(p.Assignment) ? 15 : 5;
        return (int)Math.Round(salary + seasons + role);
    }

    public Task<ApiResult<ProposalResponse>> Propose(string leagueId, string leagueTeamId, string negotiationId, ProposalRequest request)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return Done(ApiResult<ProposalResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus));
        var team = t.Value.Team;
        var n = _s.Negotiations.FirstOrDefault(x => x.Id == negotiationId && x.LeagueTeamId == leagueTeamId);
        if (n == null) return Done(NotFound<ProposalResponse>("Negociación"));
        if (n.Status != "OPEN") return Done(Conflict<ProposalResponse>("La negociación está cerrada"));
        var staff = _s.Staff.First(x => x.Id == n.LeagueStaffId);
        if (staff.LeagueTeamId != null) return Done(Conflict<ProposalResponse>("Ese miembro ya ha firmado con otro equipo"));
        if (StaffGate(team, staff) is { } gate) return Done(ApiResult<ProposalResponse>.Fail(gate.Name, gate.Message, gate.HttpStatus));
        if (request.Seasons is < 1 or > 3) return Done(Invalid<ProposalResponse>("El contrato debe ser de 1 a 3 temporadas"));
        if (request.Salary <= 0) return Done(Invalid<ProposalResponse>("El salario debe ser positivo"));

        var mine = _s.Staff.Where(x => x.LeagueTeamId == leagueTeamId && x.Role == staff.Role).ToList();
        if (mine.Count >= MaxSlots(staff.Role)) return Done(Conflict<ProposalResponse>("No te quedan plazas para ese rol"));
        bool wrongKind = staff.Role == StaffRole.DepartmentChief ? request.Assignment.Kind != "department" : request.Assignment.Kind != "driver";
        if (wrongKind) return Done(Invalid<ProposalResponse>("Asignación no válida para ese rol"));
        if (mine.Any(x => x.Assignment != null && x.Assignment.SameSlot(request.Assignment)))
            return Done(Conflict<ProposalResponse>("Ya tienes a alguien en ese puesto"));
        if (team.Finances.StaffPayroll.Remaining < request.Salary)
            return Done(Conflict<ProposalResponse>("No tienes nómina de personal suficiente"));

        int score = ProposalScore(n.Expectation, request);
        var outcome = new ProposalOutcome { Score = score };
        if (score >= AcceptanceScore)
        {
            n.Status = "ACCEPTED";
            // The signing fee bid at auction is paid now.
            ChargeStaffBid(team, staff);
            Sign(team, staff, request.Salary, request.Seasons, request.Assignment);
            outcome.Kind = "accepted";
            outcome.Staff = staff;
            outcome.LeagueTeam = team;
            Publish(leagueId, "StaffHired", new { leagueTeamId, leagueStaffId = staff.Id });
        }
        else
        {
            n.Patience--;
            if (n.Patience <= 0)
            {
                n.Status = "REJECTED";
                outcome = new ProposalOutcome { Kind = "broken" };
            }
            else
            {
                outcome.Kind = "countered";
                outcome.ExpectedWeeklySalary = n.Expectation.BaseWeeklySalary;
                outcome.PatienceLeft = n.Patience;
            }
        }
        Commit();
        return Done(ApiResult<ProposalResponse>.Ok(new ProposalResponse { Negotiation = n, Outcome = outcome }));
    }
}
