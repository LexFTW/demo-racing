using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DemoRacing.Domain;

/// <summary>Ratings as they come in the roster file (real-world scale: ~70-97 for F1 drivers).</summary>
public sealed record RosterStats(
	int Pace, int Starts, int Braking, int Feedback, int Composure, int Defending, int Racecraft,
	int Experience, int Overtaking, int Consistency, int Adaptability, int TyreManagement);

/// <summary>One driver from the roster file.</summary>
/// <param name="SeasonBonus">Points on every stat for the first season of a league (how he comes out of the last real one).</param>
public sealed record RosterEntry(string Id, string FirstName, string LastName, string CountryCode, int Overall, int Potential, RosterStats Stats, int? DorsalNumber = null, int SeasonBonus = 0, int BirthYear = 0)
{
	/// <summary>
	/// Overall rating when the roster doesn't give one: a weighted average of the stats, pace first.
	/// </summary>
	public static int OverallFrom(RosterStats s) => (int)Math.Round(
		s.Pace * 0.25 + s.Racecraft * 0.12 + s.Braking * 0.10 + s.Consistency * 0.10 + s.Overtaking * 0.08
		+ s.TyreManagement * 0.08 + s.Defending * 0.07 + s.Composure * 0.07 + s.Starts * 0.05
		+ s.Adaptability * 0.04 + s.Experience * 0.02 + s.Feedback * 0.02);

	/// <summary>Roster rating that maps to an average (50) driver in the simulation.</summary>
	public const int GridAverage = 85;
	/// <summary>Each roster point is worth this many simulation points (a 95 is a 75, a 75 is a 25).</summary>
	public const double Spread = 2.5;

	/// <summary>Simulation scale (50 = average F1 driver) from the roster scale.</summary>
	public static int Scale(double rating) => (int)Math.Round(Math.Clamp(50 + (rating - GridAverage) * Spread, 0, 100));

	/// <summary>Lap pace multiplier: +/-0.4% per pace point around the grid average (94 -> +3.6%, 75 -> -4%), so the driver outweighs strategy noise.</summary>
	public const double SkillPerPoint = 0.004;
	public double Skill => 1 + (Stats.Pace - GridAverage) * SkillPerPoint;

	/// <summary>
	/// The simulation's abilities from the roster stats: racecraft blends racecraft and overtaking,
	/// consistency blends consistency and composure, aggression leans on overtaking and defending and
	/// is tempered by composure. Feedback, experience and adaptability go as they are.
	/// </summary>
	public DriverAbilities ToAbilities() => new(
		Pace: Scale(Stats.Pace),
		Braking: Scale(Stats.Braking),
		Racecraft: Scale((Stats.Racecraft + Stats.Overtaking) / 2.0),
		Defending: Scale(Stats.Defending),
		Consistency: Scale((Stats.Consistency + Stats.Composure) / 2.0),
		TyreManagement: Scale(Stats.TyreManagement),
		Aggression: Scale(Stats.Overtaking * 0.45 + Stats.Defending * 0.35 + (2 * GridAverage - Stats.Composure) * 0.2),
		Starts: Scale(Stats.Starts),
		Feedback: Scale(Stats.Feedback),
		Experience: Scale(Stats.Experience),
		Adaptability: Scale(Stats.Adaptability));
}

/// <summary>
/// Reads the driver roster. Accepts the backend's list response (<c>{ isSuccess, value: [...] }</c>), a plain
/// array, or driver objects one after another (as copied from single-driver responses). Each driver may
/// carry its ratings as <c>stats</c> or <c>baseStats</c>; <c>overall</c> is computed when missing and
/// <c>identity.dorsalNumber</c> becomes the car number.
/// </summary>
public static class DriverRoster
{
	private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

	private sealed class Envelope { public List<Dto>? Value { get; set; } }
	private sealed class Dto
	{
		public string? Id { get; set; }
		public IdentityDto? Identity { get; set; }
		public int Overall { get; set; }
		public int Potential { get; set; }
		public RosterStats? Stats { get; set; }
		public RosterStats? BaseStats { get; set; }
		public RosterStats? PotentialStats { get; set; }
		public RosterStats? PotentialBaseStats { get; set; }
		public int SeasonBonus { get; set; }
	}
	private sealed class IdentityDto
	{
		public string? FirstName { get; set; }
		public string? LastName { get; set; }
		public int? DorsalNumber { get; set; }
		public CountryDto? Country { get; set; }
		public string? DateOfBirth { get; set; }
	}
	private sealed class CountryDto { public string? Code { get; set; } }

	public static IReadOnlyList<RosterEntry> Parse(string json)
	{
		var items = new List<Dto>();
		foreach (string chunk in TopLevelValues(json))
		{
			using var doc = JsonDocument.Parse(chunk);
			var root = doc.RootElement;
			if (root.ValueKind == JsonValueKind.Array)
				items.AddRange(root.Deserialize<List<Dto>>(Options) ?? new List<Dto>());
			else if (root.TryGetProperty("value", out _) || root.TryGetProperty("Value", out _))
				items.AddRange(root.Deserialize<Envelope>(Options)?.Value ?? new List<Dto>());
			else if (root.Deserialize<Dto>(Options) is { } single)
				items.Add(single);
		}

		var result = new List<RosterEntry>();
		var seen = new HashSet<string>();
		foreach (var d in items)
		{
			var stats = d.Stats ?? d.BaseStats;
			if (stats == null || d.Identity?.LastName == null) continue;
			string id = d.Id ?? $"{d.Identity.FirstName}-{d.Identity.LastName}";
			if (!seen.Add(id)) continue; // the same driver pasted twice
			var potential = d.PotentialStats ?? d.PotentialBaseStats;
			result.Add(new RosterEntry(
				id,
				d.Identity.FirstName ?? "",
				d.Identity.LastName,
				d.Identity.Country?.Code ?? "",
				d.Overall > 0 ? d.Overall : RosterEntry.OverallFrom(stats),
				d.Potential > 0 ? d.Potential : potential != null ? RosterEntry.OverallFrom(potential) : 0,
				stats,
				d.Identity.DorsalNumber,
				Math.Clamp(d.SeasonBonus, 0, 3),
				d.Identity.DateOfBirth is { Length: >= 4 } born && int.TryParse(born[..4], out int year) ? year : 0));
		}
		return result;
	}

	/// <summary>Splits text into its top-level JSON values (objects or arrays), so pasted objects need no wrapping array.</summary>
	private static IEnumerable<string> TopLevelValues(string text)
	{
		int depth = 0, start = -1;
		bool inString = false, escaped = false;
		for (int i = 0; i < text.Length; i++)
		{
			char c = text[i];
			if (inString)
			{
				if (escaped) escaped = false;
				else if (c == '\\') escaped = true;
				else if (c == '"') inString = false;
				continue;
			}
			if (c == '"') inString = true;
			else if (c is '{' or '[')
			{
				if (depth++ == 0) start = i;
			}
			else if (c is '}' or ']' && depth > 0 && --depth == 0)
				yield return text.Substring(start, i - start + 1);
		}
	}
}
