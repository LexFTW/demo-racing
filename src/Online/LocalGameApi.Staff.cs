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
        // Invented surnames only: the real people of the grid come from StaffRoster.
        "Ferreira", "Schmitz", "Holt", "Collins", "Marcos", "Ruiz", "Brandt", "Okafor", "Lindqvist", "Moreau",
        "Vidal", "Dunne", "Sáez", "Novak", "Keane", "Fontaine", "Ashby", "Rinaldi", "Hardwick", "Weber", "Castro", "Lund", "Brenner", "Sousa",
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
    public static int CatalogSize(string role) => StaffCatalog().Count(m => m.Role == role);

    /// <summary>
    /// The invented members of each role: ids from a fixed index (after the 2026 grid's real ones) so they stay
    /// the same whatever the real list holds. Enough for every computer-run team plus some to spare.
    /// </summary>
    private static readonly Dictionary<string, (int From, int Count)> Invented = new()
    {
        [StaffRole.RaceEngineer] = (24, 14),
        [StaffRole.DepartmentChief] = (35, 36),
        [StaffRole.PitCrew] = (0, StaffPerRole),
    };

    private static List<StaffMemberResponse>? _catalog;
    /// <summary>The real people as kept in the database (Supabase's staff_members); null: the built-in list.</summary>
    private static List<StaffMemberResponse>? _realStaff;

    /// <summary>
    /// The real people from the database (the server reads Supabase's staff_members): they replace the built-in
    /// list; invented members still fill the market.
    /// </summary>
    public static void UseRealStaff(IReadOnlyList<StaffMemberResponse>? real)
    {
        _realStaff = real?.Where(m => m.Real).ToList();
        _catalog = null;
    }

    /// <summary>The whole catalog as the server has it (the app online takes it from GET /staff).</summary>
    public static void UseCatalog(IReadOnlyList<StaffMemberResponse> catalog)
    {
        if (catalog.Count > 0) _catalog = catalog.ToList();
    }

    /// <summary>The built-in real people (StaffRoster), with their catalog ids: what the database starts from.</summary>
    public static List<StaffMemberResponse> BuiltInRealStaff() =>
        StaffRole.All.SelectMany(role =>
        {
            var real = role == StaffRole.RaceEngineer ? StaffRoster.RaceEngineers : role == StaffRole.DepartmentChief ? StaffRoster.DepartmentChiefs : System.Array.Empty<StaffRoster.Person>();
            return real.Select((p, i) => RealMember(role, i, p));
        }).ToList();

    public static List<StaffMemberResponse> StaffCatalog()
    {
        if (_catalog != null) return _catalog;
        // The real people first (the database's, else the built-in 2026 grid), then the invented ones.
        var list = new List<StaffMemberResponse>(_realStaff ?? BuiltInRealStaff());
        foreach (var role in StaffRole.All)
        {
            var (from, count) = Invented[role];
            for (int i = from; i < from + count; i++)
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
                    Specialties = role == StaffRole.DepartmentChief ? InventedSpecialties(key) : new List<string>(),
                });
            }
        }
        return _catalog = list;
    }

    /// <summary>One or two departments an invented chief knows best (a few know all three).</summary>
    private static List<string> InventedSpecialties(string key)
    {
        var order = Department.All.OrderBy(d => Roll(key + "sp" + d)).ToList();
        double r = Roll(key + "spn");
        return order.Take(r < 0.55 ? 1 : r < 0.92 ? 2 : 3).ToList();
    }

    /// <summary>
    /// A real member: stats spread a few points around his rating; experience follows his age (a veteran
    /// knows more), and a young one still has room to grow.
    /// </summary>
    public static StaffMemberResponse RealMember(string role, int i, StaffRoster.Person p)
    {
        string key = $"{role}-real-{p.Last}";
        int age = 2026 - p.Born;
        var stats = new Dictionary<string, int>();
        var potential = new Dictionary<string, int>();
        foreach (var stat in StatOrder[role])
        {
            int v = p.Overall + (int)Math.Round((Roll(key + stat) - 0.5) * 10);
            if (stat == "experience") v = Math.Max(v - 6, Math.Min(99, 40 + (age - 22) * 2));
            v = Math.Clamp(v, 30, 99);
            stats[stat] = v;
            int room = age < 38 ? 8 : age < 50 ? 4 : 1;
            potential[stat] = Math.Min(99, v + (int)(Roll(key + stat + "p") * room));
        }
        var c = StaffRoster.Countries.TryGetValue(p.Country, out var cc) ? cc : (Code: "GB", Name: "Reino Unido");
        return new StaffMemberResponse
        {
            Id = $"staff-{role.ToLowerInvariant()}-{i:D2}",
            FirstName = p.First,
            LastName = p.Last,
            Country = new Country { Code = c.Code, Name = c.Name },
            DateOfBirth = $"{p.Born}-{1 + (int)(Roll(key + "m") * 12):D2}-{1 + (int)(Roll(key + "d") * 28):D2}",
            Role = role,
            BaseStats = stats,
            PotentialBaseStats = potential,
            Specialties = p.Specialties != null ? new List<string>(p.Specialties) : new List<string>(),
            Real = true,
        };
    }

    /// <summary>Does this chief know this department? (no specialties on record: every department counts.)</summary>
    public static bool KnowsDepartment(string staffId, string? department)
    {
        if (department == null) return true;
        var c = StaffCatalog().FirstOrDefault(m => m.Id == staffId);
        return c == null || c.Specialties.Count == 0 || c.Specialties.Contains(department);
    }

    /// <summary>How much a chief's specialty moves his work: +5 in his field, −10 in design and innovation out of it.</summary>
    public const int SpecialtyBonus = 5, OffSpecialtyPenalty = 10;

    /// <summary>A department chief's stats as they count in the department he runs (his specialty or not).</summary>
    public static Dictionary<string, int> ChiefStatsIn(LeagueStaffMarketItemResponse s, string? department)
    {
        var st = new Dictionary<string, int>(s.Stats);
        if (s.Role != StaffRole.DepartmentChief || department == null) return st;
        bool knows = KnowsDepartment(s.StaffId, department);
        foreach (var k in new[] { "design", "innovation", "reliability" })
        {
            if (!st.TryGetValue(k, out var v)) continue;
            st[k] = knows ? Math.Min(99, v + SpecialtyBonus) : k == "reliability" ? v : Math.Max(1, v - OffSpecialtyPenalty);
        }
        return st;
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

    /// <summary>Instantiates the catalog in the league: everyone starts free in the market.</summary>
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

        // Nobody starts with staff: the computer-run teams win theirs at auction too (LocalGameApi.StaffAi).
    }

    /// <summary>
    /// Brings leagues saved with an older staff catalog up to date: the members they lack join the market, and
    /// where the staff market hasn't closed yet (driver auction or staff negotiations) the AI lets go of what
    /// the old rules gave it at the start, to win its staff at auction like everyone else (managers keep theirs).
    /// </summary>
    /// <summary>Members of the catalog a league doesn't have yet join its market (free). Returns how many.</summary>
    public int SyncStaffCatalog()
    {
        int added = 0;
        foreach (var league in _s.Leagues.Where(l => l.Status != LeagueStatus.Waiting).ToList())
        {
            var have = _s.Staff.Where(x => x.LeagueId == league.Id).Select(x => x.StaffId).ToHashSet();
            if (have.Count == 0) continue;
            foreach (var m in StaffCatalog().Where(m => !have.Contains(m.Id)))
            {
                _s.Staff.Add(new LeagueStaffMarketItemResponse
                {
                    Id = NewId(), StaffId = m.Id, LeagueId = league.Id, Role = m.Role,
                    Stats = new Dictionary<string, int>(m.BaseStats), PotentialStats = new Dictionary<string, int>(m.PotentialBaseStats),
                    Form = m.BaseStats.Keys.ToDictionary(k => k, _ => 0),
                });
                added++;
            }
        }
        if (added > 0) Commit();
        return added;
    }

    private void UpdateLeagueStaff()
    {
        SyncStaffCatalog();
        foreach (var league in _s.Leagues.Where(l => l.Status != LeagueStatus.Waiting).ToList())
        {
            if (!_s.Staff.Any(x => x.LeagueId == league.Id)) continue;
            if (league.Status is not (LeagueStatus.DriverAuction or LeagueStatus.StaffNegotiations)) continue;
            var ai = _s.LeagueTeams.Where(t => t.LeagueId == league.Id && IsAiTeam(t)).Select(t => t.Id).ToHashSet();
            foreach (var s in _s.Staff.Where(x => x.LeagueId == league.Id && x.LeagueTeamId != null && ai.Contains(x.LeagueTeamId)).ToList())
            {
                var team = _s.LeagueTeams.First(t => t.Id == s.LeagueTeamId);
                if (s.Contract != null) team.Finances.StaffPayroll.Committed = Math.Max(0, team.Finances.StaffPayroll.Committed - s.Contract.Salary);
                team.StaffIds.Remove(s.Id);
                s.LeagueTeamId = null;
                s.Assignment = null;
                s.Contract = null;
                s.Signings++; // a fresh auction for him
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
                    ? StaffAssignment.ForDepartment(StaffCatalog().FirstOrDefault(c => c.Id == staff.StaffId)?.Specialties.FirstOrDefault() ?? Department.All[(int)(Roll(key + "a") * 3)])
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
