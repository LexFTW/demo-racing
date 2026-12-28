using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain;

/// <param name="Color">Primary livery colour as a hex string, used for car rendering and UI accents.</param>
/// <param name="CarPerformance">Relative car performance factor (1 = midfield baseline).</param>
/// <param name="AssetId">Id of the team in the art pack (logo file name, and the suffix of each driver's
/// portrait in this team's race suit).</param>
public sealed record Team(string Id, string Name, string ShortName, string Color, double CarPerformance, string AssetId = "");

/// <summary>Driver ratings on a 0-100 scale (50 = average F1 driver).</summary>
/// <param name="Pace">Raw speed over a lap.</param>
/// <param name="Braking">Late braking: time gained in braking zones.</param>
/// <param name="Racecraft">Finishing a pass once alongside.</param>
/// <param name="Defending">How readily the driver covers an attack.</param>
/// <param name="Consistency">Lap-to-lap variation (higher = steadier).</param>
/// <param name="TyreManagement">How gently the driver uses the tyres.</param>
/// <param name="Aggression">Appetite for pushing and blocking.</param>
/// <param name="Starts">Getting off the line: time gained or lost in the first seconds of the race.</param>
/// <param name="Feedback">How well he reads the car: in practice the set-up zone narrows sooner.</param>
/// <param name="Experience">Years in the job: fewer mistakes and offs, above all in the first laps.</param>
/// <param name="Adaptability">How he copes with the rain: fewer mistakes and less time lost on a wet track.</param>
public sealed record DriverAbilities(int Pace, int Braking, int Racecraft, int Defending, int Consistency, int TyreManagement, int Aggression, int Starts = 50,
	int Feedback = 50, int Experience = 50, int Adaptability = 50)
{
	public static readonly DriverAbilities Average = new(50, 50, 50, 50, 50, 50, 50);
}

/// <param name="Skill">Relative driver skill multiplier (1 = baseline), derived from <see cref="DriverAbilities.Pace"/>.</param>
/// <param name="Riskiness">Tendency to take risks; reserved for incident probability.</param>
/// <param name="Country">ISO country code (from the roster), empty for generated drivers.</param>
/// <param name="Overall">Overall rating from the roster (0 for generated drivers).</param>
public sealed record Driver(string Id, string TeamId, string Name, int Number, double Skill, double Riskiness, DriverAbilities Abilities, string Country = "", int Overall = 0)
{
	/// <summary>Three-letter TV code (VER, ALO...). Unique on the grid: set by <see cref="Drivers"/>.</summary>
	public string Code { get; init; } = "";
	/// <summary>Id in the roster file (used to find the driver's portrait); empty for generated drivers.</summary>
	public string RosterId { get; init; } = "";
	/// <summary>Stable identity across grids and leagues (roster id, or "gen-…" for a generated driver).</summary>
	public string Key { get; init; } = "";
	/// <summary>Points on every stat for a league's first season (from the roster: the last real season).</summary>
	public int SeasonBonus { get; init; }
	/// <summary>Year of birth (from the roster; 0 = unknown).</summary>
	public int BirthYear { get; init; }
}

/// <summary>
/// The eleven F1 teams of 2026 (22 cars) with their broadcast colours. Car performance values are game
/// balance, not a prediction.
/// </summary>
public static class Teams
{
	public static readonly IReadOnlyList<Team> All = new[]
	{
		new Team("astonmartin", "Aston Martin", "AMR", "#229971", 1.000, "9076f2ed-6439-5784-bc5c-f5c93955d41e"),
		new Team("redbull", "Red Bull Racing", "RBR", "#3671C6", 1.007, "5b82ba35-4f1c-50f2-a48d-c2a99071d27e"),
		new Team("ferrari", "Ferrari", "FER", "#E8002D", 1.007, "d39739c2-d2a6-5c27-944d-8dbdc7d78127"),
		new Team("mercedes", "Mercedes", "MER", "#27F4D2", 1.009, "3ccd5e45-eb31-525e-8e27-a9ac48a6e0cb"),
		new Team("mclaren", "McLaren", "MCL", "#FF8000", 1.008, "e92472e6-18ff-5526-b20a-507d60041103"),
		new Team("alpine", "Alpine", "ALP", "#FF87BC", 0.998, "c7ef6e3a-c14d-5814-868c-f208710f5296"),
		new Team("williams", "Williams", "WIL", "#1868DB", 1.001, "e58713bc-1639-5fe2-95b0-efa311ba5a24"),
		new Team("racingbulls", "Racing Bulls", "RB", "#6692FF", 0.999, "c84f92e2-99b6-58e8-851a-49b79fe678b5"),
		new Team("haas", "Haas", "HAA", "#B6BABD", 0.997, "7f93ae2c-af13-5aaf-9461-8ca136812c4a"),
		new Team("audi", "Audi", "AUD", "#D9D9D9", 0.996, "2bc69359-2838-58cd-b5eb-3967270b45ad"),
		new Team("cadillac", "Cadillac", "CAD", "#5C5C5C", 0.993, "9e8015df-8825-510d-9936-c517223ae6d9"),
	};

	private static readonly Dictionary<string, Team> ById = All.ToDictionary(t => t.Id);

	public static Team Get(string id) => ById[id];

	/// <summary>
	/// League races: each car's pace on this circuit, by car id ("{team}-{slot}"), from its developed parts
	/// (<see cref="CarDevelopment.Pace"/>; every car starts at 1). Null = the default grid
	/// (<see cref="Team.CarPerformance"/>), for quick races.
	/// </summary>
	public static IReadOnlyDictionary<string, double>? CarOverride { get; set; }

	/// <summary>League races: what each car's team facilities change in the race (lap-time noise, tyre wear), by car id.</summary>
	public static IReadOnlyDictionary<string, CarTraits>? Traits { get; set; }

	public static CarTraits TraitsOf(string carId) => Traits != null && Traits.TryGetValue(carId, out var t) ? t : CarTraits.None;

	public static double CarPerformanceOf(string carId, string teamId) =>
		CarOverride != null ? CarOverride.TryGetValue(carId, out var p) ? p : 1.0 : 1 + (Get(teamId).CarPerformance - 1) * QuickCarScale;

	/// <summary>
	/// Quick races (real grid): how much the car gaps of <see cref="Team.CarPerformance"/> are stretched so
	/// the car weighs as in the starting era (1 = as listed). Set by the game; the tests keep 1.
	/// </summary>
	public static double QuickCarScale { get; set; } = 1;
}

/// <summary>
/// The 20 drivers on the grid, two per team (car ids are "{team}-1" / "{team}-2"). By default they are
/// generated deterministically; <see cref="UseRoster"/> replaces them with real drivers from a roster file.
/// </summary>
public static class Drivers
{
	private static readonly string[] FirstNames =
	{
		"Fernando", "Lewis", "Kai", "Noah", "Elio", "Hugo", "Ivan", "Yuki", "Theo", "Mateo",
		"Oscar", "Felix", "Ravi", "Dante", "Milo", "Axel", "Enzo", "Leon", "Caio", "Bruno",
	};

	private static readonly string[] LastNames =
	{
		"Alonso", "Hamilton", "Nakamura", "Keller", "Moreau", "Santini", "Kessler", "Lindgren",
		"Pereira", "Hartmann", "Novak", "Brandt", "Costa", "Weiss", "Dubois", "Ferraro",
		"Larsson", "Okafor", "Reyes", "Horvat",
	};

	private static IReadOnlyList<Driver> _all = WithCodes(Generated());
	private static Dictionary<string, Driver> _byId = _all.ToDictionary(d => d.Id);

	/// <summary>
	/// Every driver a league may hold, by key (<see cref="KeyOf"/>): the generated grid and reserves and the
	/// whole roster, as they are before any training. A lineup finds its drivers here, so leagues keep their
	/// drivers when the roster changes or grows.
	/// </summary>
	private static readonly Dictionary<string, Driver> _known = new();
	private static IReadOnlyList<Driver> _pool = Array.Empty<Driver>();

	static Drivers() => Remember(_all);

	private static void Remember(IEnumerable<Driver> drivers)
	{
		foreach (var d in drivers) _known[KeyOf(d)] = d;
	}

	/// <summary>The whole roster (beyond the grid and its reserves): every real driver a league can have.</summary>
	public static IReadOnlyList<Driver> Pool => _pool;

	/// <summary>A driver by key (<see cref="KeyOf"/>), from any grid or roster seen so far.</summary>
	public static Driver? Find(string key) => _known.TryGetValue(key, out var d) ? d : Generations.AsDriver(key);

	public static IReadOnlyList<Driver> All => _all;

	/// <summary>Number of drivers without a seat on the grid (the leagues' free agents).</summary>
	public const int ReserveCount = 12;

	private static IReadOnlyList<Driver>? _reserves;

	/// <summary>
	/// Drivers without a seat: the free agents a league starts with (those the auction leaves unsold join
	/// them). Not on the grid until a lineup seats one (<see cref="UseLineup"/>). From the roster when there
	/// is one (the next best after the 22 on the grid), else generated, rated below the grid.
	/// </summary>
	public static IReadOnlyList<Driver> Reserves => _reserves ??= Remembered(GeneratedReserves(new HashSet<string>()));

	private static List<Driver> Remembered(List<Driver> drivers)
	{
		Remember(drivers);
		return drivers;
	}

	/// <summary>
	/// How much of the drivers' pace rating counts (the era's <see cref="Era.DriverScale"/>; 1 = the
	/// roster's full spread). Set by the game for each weekend; the tests keep 1.
	/// </summary>
	public static double SkillScale { get; set; } = 1;

	public static Driver Get(string id) => _byId[id];

	/// <summary>True when the grid comes from a roster file rather than the generated drivers.</summary>
	public static bool FromRoster { get; private set; }

	/// <summary>Back to the generated grid.</summary>
	public static void UseGenerated()
	{
		Set(Generated());
		_reserves = Remembered(GeneratedReserves(new HashSet<string>()));
		Remember(_all);
		FromRoster = false;
	}

	private static readonly string[] ReserveFirst = { "Jonas", "Marco", "Tomás", "Ilya", "Rafael", "Sven", "Adrien", "Kenta", "Luca", "Diego", "Niklas", "Pablo", "Arvid", "Owen" };
	private static readonly string[] ReserveLast = { "Vidal", "Strand", "Ricci", "Moran", "Bauer", "Leclair", "Ogawa", "Petrov", "Duarte", "Fischer", "Lowe", "Navarro", "Holm", "Sato" };

	/// <summary>Generated free agents: young hopefuls and veterans, rated below the grid's own drivers.</summary>
	private static List<Driver> GeneratedReserves(HashSet<string> takenSurnames)
	{
		var list = new List<Driver>();
		for (int k = 0; list.Count < ReserveCount && k < ReserveFirst.Length * 2; k++)
		{
			string last = ReserveLast[k % ReserveLast.Length];
			if (takenSurnames.Contains(last)) continue;
			int Rate(int salt) => 30 + (k * salt + salt * 5) % 41; // 30..70
			int pace = 28 + k * 11 % 30;                             // 28..57: below the grid
			list.Add(new Driver(
				Id: $"res-gen-{k + 1}", TeamId: "", Name: $"{ReserveFirst[k % ReserveFirst.Length]} {last}",
				Number: 40 + k, Skill: 1 + (pace - 50) * (RosterEntry.SkillPerPoint / RosterEntry.Spread), Riskiness: 0.3 + k * 7 % 10 / 20.0,
				Abilities: new DriverAbilities(Pace: pace, Braking: Rate(13), Racecraft: Rate(29), Defending: Rate(41), Consistency: Rate(17),
					TyreManagement: Rate(23), Aggression: Rate(31), Starts: Rate(19))) { Key = $"res-gen-{k + 1}" });
		}
		return list;
	}

	/// <summary>
	/// Builds the grid from a roster: the 20 best by overall rating (ties by name, so it's deterministic),
	/// placed best-first into the teams ranked by car performance (the best two drivers in the best car,
	/// the better of each pair in seat 1). If the roster has fewer than 20, generated drivers fill the
	/// remaining seats. Ratings are converted with <see cref="RosterEntry.ToAbilities"/>.
	/// </summary>
	public static void UseRoster(IReadOnlyList<RosterEntry> roster)
	{
		int seats = Teams.All.Count * 2;
		var picked = roster
			.OrderByDescending(r => r.Overall)
			.ThenBy(r => r.LastName, System.StringComparer.Ordinal)
			.ThenBy(r => r.FirstName, System.StringComparer.Ordinal)
			.Take(seats)
			.ToList();
		var teams = Teams.All.OrderByDescending(t => t.CarPerformance).ThenBy(t => t.Id, System.StringComparer.Ordinal).ToList();
		var generated = Generated();
		var result = new List<Driver>();
		// Car numbers: the drivers' own dorsal numbers; anyone without one gets the lowest free number.
		var takenSurnames = new HashSet<string>(picked.Select(r => r.LastName), StringComparer.OrdinalIgnoreCase);
		var usedNumbers = new HashSet<int>(picked.Where(r => r.DorsalNumber is > 0).Select(r => r.DorsalNumber!.Value));
		int NextFree()
		{
			int n = 1;
			while (usedNumbers.Contains(n)) n++;
			usedNumbers.Add(n);
			return n;
		}
		for (int slot = 0; slot < seats; slot++)
		{
			var team = teams[slot / 2];
			string id = $"{team.Id}-{slot % 2 + 1}";
			if (slot < picked.Count)
			{
				var r = picked[slot];
				result.Add(new Driver(
					Id: id,
					TeamId: team.Id,
					Name: $"{r.FirstName} {r.LastName}",
					Number: r.DorsalNumber is > 0 ? r.DorsalNumber.Value : NextFree(),
					Skill: r.Skill,
					Riskiness: Math.Clamp((100 - r.Stats.Composure) / 40.0, 0.1, 1.0),
					Abilities: r.ToAbilities(),
					Country: r.CountryCode,
					Overall: r.Overall) { RosterId = r.Id, Key = r.Id, BirthYear = r.BirthYear, SeasonBonus = r.SeasonBonus });
			}
			else
			{
				// Fill with a generated driver, rated below the real ones (30-54 pace on the simulation
				// scale) and with the same pace -> skill rule, so stand-ins never outrun the roster.
				// Skip generated names that clash with a real driver's surname (no second "Alonso").
				var g = generated.First(x => !takenSurnames.Contains(x.Name.Split(' ')[^1]));
				takenSurnames.Add(g.Name.Split(' ')[^1]);
				int pace = 30 + slot * 7 % 25;
				result.Add(g with
				{
					Id = id,
					TeamId = team.Id,
					Number = NextFree(),
					Skill = 1 + (pace - 50) * (RosterEntry.SkillPerPoint / RosterEntry.Spread),
					Abilities = g.Abilities with { Pace = pace },
				});
			}
		}
		// Keep the usual order (by team list, seat 1 then 2) so everything that enumerates drivers is stable.
		var order = Teams.All.Select((t, i) => (t.Id, i)).ToDictionary(x => x.Id, x => x.i);
		Set(result.OrderBy(d => order[d.TeamId]).ThenBy(d => d.Id, System.StringComparer.Ordinal).ToList());
		FromRoster = true;

		// The next best of the roster have no seat; generated ones make up the rest.
		var spareRoster = roster.Except(picked)
			.OrderByDescending(r => r.Overall).ThenBy(r => r.LastName, System.StringComparer.Ordinal).ThenBy(r => r.FirstName, System.StringComparer.Ordinal)
			.Take(ReserveCount)
			.Select((r, k) => new Driver(
				Id: $"res-{k + 1}", TeamId: "", Name: $"{r.FirstName} {r.LastName}",
				Number: r.DorsalNumber is > 0 && !usedNumbers.Contains(r.DorsalNumber.Value) ? r.DorsalNumber.Value : NextFree(),
				Skill: r.Skill, Riskiness: Math.Clamp((100 - r.Stats.Composure) / 40.0, 0.1, 1.0),
				Abilities: r.ToAbilities(), Country: r.CountryCode, Overall: r.Overall) { RosterId = r.Id, Key = r.Id, BirthYear = r.BirthYear })
			.ToList();
		foreach (var d in spareRoster) takenSurnames.Add(d.Name.Split(' ')[^1]);
		_reserves = spareRoster.Concat(GeneratedReserves(takenSurnames).Take(ReserveCount - spareRoster.Count)).ToList();

		// The rest of the roster: free agents for every league (Pool), and findable for lineups.
		int extra = 0;
		_pool = roster
			.OrderByDescending(r => r.Overall).ThenBy(r => r.LastName, System.StringComparer.Ordinal).ThenBy(r => r.FirstName, System.StringComparer.Ordinal)
			.Select(r => new Driver(
				Id: $"pool-{++extra}", TeamId: "", Name: $"{r.FirstName} {r.LastName}",
				Number: r.DorsalNumber is > 0 ? r.DorsalNumber.Value : 60 + extra,
				Skill: r.Skill, Riskiness: Math.Clamp((100 - r.Stats.Composure) / 40.0, 0.1, 1.0),
				Abilities: r.ToAbilities(), Country: r.CountryCode, Overall: r.Overall) { RosterId = r.Id, Key = r.Id, BirthYear = r.BirthYear, SeasonBonus = r.SeasonBonus })
			.ToList();
		Remember(_pool);
		Remember(_all);
		Remember(_reserves);
	}

	/// <summary>
	/// TV codes: the first three letters of the surname; if that is taken (Perez / Pereira), the first two
	/// plus a later letter of the surname, then of the first name. Better-rated drivers keep the plain code.
	/// </summary>
	private static List<Driver> WithCodes(IEnumerable<Driver> drivers)
	{
		var taken = new HashSet<string>();
		var codes = new Dictionary<string, string>();
		foreach (var d in drivers.OrderByDescending(d => d.Overall).ThenBy(d => d.Id, StringComparer.Ordinal))
		{
			string last = new string(d.Name.Split(' ')[^1].Where(char.IsLetter).ToArray()).ToUpperInvariant();
			string first = new string(d.Name.Split(' ')[0].Where(char.IsLetter).ToArray()).ToUpperInvariant();
			if (last.Length < 3) last = (last + "XXX")[..3];
			string code = last[..3];
			foreach (char c in last[3..] + first)
			{
				if (!taken.Contains(code)) break;
				code = last[..2] + c;
			}
			for (char c = 'A'; taken.Contains(code) && c <= 'Z'; c++) code = last[..2] + c;
			taken.Add(code);
			codes[d.Id] = code;
		}
		return drivers.Select(d => d with { Code = codes[d.Id] }).ToList();
	}

	/// <summary>Stable id of a driver across grids and leagues: the roster id, or the stand-in's name.</summary>
	public static string KeyOf(Driver d) => d.Key.Length > 0 ? d.Key : d.RosterId.Length > 0 ? d.RosterId : "gen-" + d.Id;

	/// <summary>
	/// Seats the current grid by a league's lineup (team id → driver keys from <see cref="KeyOf"/>): car
	/// ids stay "{team}-1/2" in lineup order. Drivers missing from the lineup fill any empty seat, so the
	/// grid always has two per team.
	/// </summary>
	public static void UseLineup(IReadOnlyDictionary<string, List<string>> lineup, IReadOnlyDictionary<string, Dictionary<string, int>>? trained = null)
	{
		var byKey = new Dictionary<string, Driver>(_known);
		foreach (var d in _all.Concat(Reserves)) byKey.TryAdd(KeyOf(d), d);
		var used = new HashSet<string>();
		var seats = new List<(Team Team, int Seat, Driver? Driver)>();
		foreach (var team in Teams.All)
		{
			var keys = lineup.TryGetValue(team.Id, out var k) ? k : new List<string>();
			for (int seat = 0; seat < 2; seat++)
			{
				var found = seat < keys.Count ? byKey.TryGetValue(keys[seat], out var known) ? known : Generations.AsDriver(keys[seat]) : null;
				Driver? d = found != null && used.Add(keys[seat]) ? found : null;
				seats.Add((team, seat, d));
			}
		}
		var spare = new Queue<Driver>(_all.Where(d => !used.Contains(KeyOf(d))));
		var result = seats.Select(s =>
		{
			var d = s.Driver ?? spare.Dequeue();
			// League drivers race with the points they have trained (DriverProgression).
			if (trained != null && trained.TryGetValue(KeyOf(d), out var t)) d = DriverProgression.Apply(d, t);
			return d with { Id = $"{s.Team.Id}-{s.Seat + 1}", TeamId = s.Team.Id };
		}).ToList();
		Set(result);
	}

	/// <summary>The current grid, to put back after a temporary lineup (<see cref="Restore"/>).</summary>
	public static (IReadOnlyList<Driver> Drivers, bool FromRoster) Save() => (_all.ToList(), FromRoster);

	public static void Restore((IReadOnlyList<Driver> Drivers, bool FromRoster) saved)
	{
		Set(saved.Drivers);
		FromRoster = saved.FromRoster;
	}

	private static void Set(IReadOnlyList<Driver> drivers)
	{
		drivers = WithCodes(drivers);
		_all = drivers;
		_byId = drivers.ToDictionary(d => d.Id);
	}

	private static IReadOnlyList<Driver> Generated() => Teams.All
		.SelectMany((team, teamIndex) => new[] { 0, 1 }.Select(seat =>
		{
			int index = teamIndex * 2 + seat;
			int Rate(int salt) => 35 + (index * salt + salt * 7) % 51; // 35..85, varied per attribute
			int pace = 40 + (index * 37 % 10) * 6 + (seat == 0 ? 6 : 0); // 40..100: the old skill spread
			var abilities = new DriverAbilities(
				Pace: System.Math.Min(100, pace),
				Braking: Rate(13),
				Racecraft: Rate(29),
				Defending: Rate(41),
				Consistency: Rate(17),
				TyreManagement: Rate(23),
				Aggression: Rate(31),
				Starts: Rate(19));
			return new Driver(
				Id: $"{team.Id}-{(seat == 0 ? "1" : "2")}",
				TeamId: team.Id,
				Name: $"{FirstNames[index % FirstNames.Length]} {LastNames[index % LastNames.Length]}",
				Number: index + 1,
				Skill: 0.97 + (index * 37 % 10) / 100.0 + (seat == 0 ? 0.015 : 0),
				Riskiness: 0.2 + (index * 53 % 10) / 20.0,
				Abilities: abilities) { Key = $"gen-{team.Id}-{seat + 1}" };
		}))
		.ToList();
}

/// <summary>A car's race traits from its team's facilities: lap-time noise and tyre wear multipliers.</summary>
public readonly record struct CarTraits(double Noise, double TyreWear)
{
	public static readonly CarTraits None = new(1, 1);
}
