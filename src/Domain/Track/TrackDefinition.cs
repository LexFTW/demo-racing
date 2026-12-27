using System.Collections.Generic;

namespace DemoRacing.Domain.Track;

/// <summary>2D point in track space (same units as the web demo's canvas).</summary>
public readonly record struct TrackPoint(double X, double Y);

public enum TrackBiome { Temperate, Desert, Urban }

public enum TimeOfDay { Day, Evening, Night, Twilight }

/// <summary>
/// A circuit's climate for its race weekend, from the real venue's weather record.
/// </summary>
/// <param name="RainChance">Probability (0..1) that a session sees rain.</param>
/// <param name="HeavyShare">Of the showers, the share that are heavy (full wets) rather than light (intermediates).</param>
/// <param name="Changeability">0..1: how often a wet session changes (several showers, starting dry and turning wet).</param>
/// <param name="AirTemp">Typical air temperature (°C) at the session's time of day.</param>
public sealed record WeatherProfile(double RainChance, double HeavyShare, double Changeability, double AirTemp)
{
    public static readonly WeatherProfile Dry = new(0, 0, 0, 25);
    public static readonly WeatherProfile Default = new(0.2, 0.3, 0.5, 22);
}

/// <param name="EntryProgress">Progress along the circuit where cars diverge into the pit lane.</param>
/// <param name="ExitProgress">Progress where cars rejoin.</param>
/// <param name="CenterProgress">Where the pit boxes are centred and a pitting car stops.</param>
public sealed record PitLaneDefinition(double EntryProgress, double ExitProgress, double CenterProgress);

/// <summary>A gravel run-off on the outside of a sharp corner, where a car can slide off and park.</summary>
public sealed record EscapeZoneDefinition(double ApexProgress, double EntryProgress, double ExitProgress);

/// <summary>DRS zone: detection happens as a car enters it; open from <paramref name="Start"/> to <paramref name="End"/> (lap fractions).</summary>
public sealed record DrsZone(double Start, double End);

/// <summary>Raw baked circuit outline (see <c>TrackData.Generated.cs</c>).</summary>
public sealed record RawTrack(string Id, string Name, double TrackWidth, TrackBiome Biome, TimeOfDay TimeOfDay, double? PitForwardBias, double[] Points);

/// <summary>Fully derived circuit: evenly arc-length-spaced centre line plus everything computed from it.</summary>
public sealed class TrackDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required double TrackWidth { get; init; }
    /// <summary>Densely sampled racing line; sample 0 is the start/finish line.</summary>
    public required IReadOnlyList<TrackPoint> CenterLine { get; init; }
    /// <summary>Heading (radians, atan2 in track space) at each centre-line sample.</summary>
    public required double[] Headings { get; init; }
    /// <summary>
	/// Per-sample pace multiplier from the circuit's physical speed profile (braking zones, apex speeds,
	/// acceleration out of corners). Normalised so a lap still takes the reference lap time.
	/// </summary>
	public required double[] CornerFactor { get; init; }
	/// <summary>Reference speed (km/h) of a car at pace 1.0 at each sample, from the same profile.</summary>
	public required double[] SpeedKmh { get; init; }
	public required PitLaneDefinition PitLane { get; init; }
	public required IReadOnlyList<EscapeZoneDefinition> EscapeZones { get; init; }
	/// <summary>DRS zones on the longest full-throttle straights (one or two per circuit).</summary>
	public IReadOnlyList<DrsZone> DrsZones { get; init; } = System.Array.Empty<DrsZone>();
	/// <summary>Signed curvature (1/track unit) of the centre line at each sample; positive turns towards +lateral.</summary>
	public required double[] Curvature { get; init; }
	/// <summary>Racing line: sideways offset from the centre line at each sample, in track units (see <c>TrafficModel.ComputeRacingLine</c>).</summary>
	public required double[] RacingLine { get; init; }
	/// <summary>Lap length in track units.</summary>
	public required double Length { get; init; }
	/// <summary>+1/-1: which side (in the lateral convention) the pit lane sits on. Always the outside of the circuit.</summary>
	public required double PitSide { get; init; }
	/// <summary>Height of the racing line at each centre-line sample, in metres of the 3D world.</summary>
	public required double[] Elevation { get; init; }
	/// <summary>
	/// How hard it is to overtake (0 = easy, 1 = almost impossible), from the real circuit's reputation:
	/// outside the Overtake Mode zones a car only pulls out to pass at that fraction of the braking zones.
	/// </summary>
	public double OvertakingDifficulty { get; init; } = 0.5;
	/// <summary>
	/// How much energy the circuit puts into the tyres (°C on the temperature target): fast, loaded corners
	/// heat them (Silverstone), slow street corners leave them cold (Monaco). Decides the best out-lap
	/// preparation in qualifying.
	/// </summary>
	public double TyreEnergy { get; init; }
	/// <summary>
	/// Laps of the Grand Prix, as in F1: the real race's laps (305 km rounded up; Monaco 260 km), so short
	/// circuits run more laps and long ones fewer.
	/// </summary>
	public int RaceLaps { get; init; } = 30;
	public TrackBiome Biome { get; init; } = TrackBiome.Temperate;
	public TimeOfDay TimeOfDay { get; init; } = TimeOfDay.Day;
	/// <summary>Climate probabilities of the weekend (rain chance, showers' intensity, changeability, temperature).</summary>
	public WeatherProfile Weather { get; init; } = WeatherProfile.Default;
}
