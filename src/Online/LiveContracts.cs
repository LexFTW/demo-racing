using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using DemoRacing.Simulation;

namespace DemoRacing.Online;

/// <summary>Stage of a live weekend (sessions and the breaks between them).</summary>
public static class LiveStage
{
    public const string Practice = "practice";
    public const string Qualifying = "qualifying";
    public const string Race = "race";

    public static string Of(SessionType s) => s switch { SessionType.Practice => Practice, SessionType.Qualifying => Qualifying, _ => Race };
    public static SessionType Session(string stage) => stage switch { Practice => SessionType.Practice, Qualifying => SessionType.Qualifying, _ => SessionType.Race };
}

/// <summary>
/// One frame of a live Grand Prix weekend, sent by the server to every manager of the league over the
/// WebSocket (<c>LiveFrame</c>), a few times a second. Most frames carry only where each car is
/// (<see cref="Cars"/>, in the order of <see cref="CarIds"/>); every few seconds a full frame also
/// carries every car's whole state and each manager's orders, tyre sets and plans.
/// </summary>
public sealed class LiveFrame
{
    public string LeagueId { get; set; } = "";
    public int Round { get; set; }
    public string TrackId { get; set; } = "";
    /// <summary><see cref="LiveStage"/>.</summary>
    public string Stage { get; set; } = LiveStage.Practice;
    /// <summary>Server ticks since the session started (30 a second).</summary>
    public long Tick { get; set; }
    public bool Full { get; set; }
    public RaceStatus Status { get; set; }
    public int Lap { get; set; }
    public int TotalLaps { get; set; }
    public double Elapsed { get; set; }
    public int StartLights { get; set; } = -1;
    public int Speed { get; set; } = 1;
    public bool Running { get; set; }
    public SessionInfo? Session { get; set; }
    public WeatherInfo? Weather { get; set; }
    public SafetyCarState? SafetyCar { get; set; }
    /// <summary>Car ids, in the order of <see cref="Cars"/>.</summary>
    public List<string> CarIds { get; set; } = new();
    /// <summary>Per car: position, lap, lap fraction, lateral, speed, gap to the leader, gap to the car ahead, flags (<see cref="LiveCarFlags"/>), mistake, contacts, their force; and at its box, the stop's seconds, the fuel it takes (kg) and the tyres it gets.</summary>
    public List<double[]> Cars { get; set; } = new();
    /// <summary>Full frames: every car's whole state.</summary>
    public List<RaceCarState>? States { get; set; }
    /// <summary>Full frames: each manager's cars (orders, plan, tyre sets).</summary>
    public List<LiveTeamState>? Teams { get; set; }
    /// <summary>What happened since the last frame (overtakes, radio, flags...).</summary>
    public List<RaceEvent>? Events { get; set; }
    /// <summary>A break between sessions (or the strategy window before the race): what comes next and when.</summary>
    public string? Break { get; set; }
    public int BreakEndsIn { get; set; }
    /// <summary>Teams whose manager is there now (the AI runs the rest); it changes as they come and go.</summary>
    public List<string> HumanTeams { get; set; } = new();
    /// <summary>The weekend is over and the result is saved.</summary>
    public bool Done { get; set; }
}

[Flags]
public enum LiveCarFlags
{
    None = 0, PitLane = 1, InGarage = 2, Retired = 4, Finished = 8, OffTrack = 16, Limping = 32,
    BlueFlag = 64, Overtake = 128, Passing = 256, Defending = 512, Eliminated = 1024, PitRequested = 2048,
}

public sealed class LiveTeamState
{
    public string TeamId { get; set; } = "";
    public List<LiveCarOrders> Cars { get; set; } = new();
}

public sealed class LiveCarOrders
{
    public string CarId { get; set; } = "";
    public DriverMode Mode { get; set; }
    public bool PitRequested { get; set; }
    public EnergyMode Energy { get; set; }
    public List<PlannedStop>? Plan { get; set; }
    public List<TyreSet>? TyreSets { get; set; }
    public OutLapPrep Prep { get; set; } = OutLapPrep.Normal;
    public FuelLoad FuelLoad { get; set; } = FuelLoad.Normal;
    public bool FuelSave { get; set; }
}

/// <summary>An order from a manager to one of his cars in a live weekend.</summary>
public sealed class LiveCommand
{
    public string LeagueTeamId { get; set; } = "";
    public string CarId { get; set; } = "";
    /// <summary>mode, pit, energy, fuel-load, fuel-save, strategy, start-tyre, send-out, call-in, prep, setup, ping.</summary>
    public string Kind { get; set; } = "";
    public DriverMode? Mode { get; set; }
    public bool? Pit { get; set; }
    public TyreCompound? Compound { get; set; }
    public bool? NewSet { get; set; }
    public EnergyMode? Energy { get; set; }
    /// <summary>fuel-load: the load before the start; fuel-save: save fuel on/off.</summary>
    public FuelLoad? Fuel { get; set; }
    public bool? Save { get; set; }
    public bool? Priority { get; set; }
    public OutLapPrep? Prep { get; set; }
    public CarSetup? Setup { get; set; }
    public List<PlannedStop>? Stops { get; set; }
}

/// <summary>JSON for live frames: compact numbers, and infinite gaps (retired cars) written as strings.</summary>
public static class LiveJson
{
    public static readonly JsonSerializerOptions Options = Build();

    private static JsonSerializerOptions Build()
    {
        var o = new JsonSerializerOptions(Json.Options);
        o.Converters.Add(new CompactDouble());
        return o;
    }

    private sealed class CompactDouble : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String
                ? reader.GetString() switch { "Infinity" => double.PositiveInfinity, "-Infinity" => double.NegativeInfinity, _ => double.NaN }
                : reader.GetDouble();

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
        {
            if (double.IsPositiveInfinity(value)) writer.WriteStringValue("Infinity");
            else if (double.IsNegativeInfinity(value)) writer.WriteStringValue("-Infinity");
            else if (double.IsNaN(value)) writer.WriteStringValue("NaN");
            else
            {
                double a = Math.Abs(value);
                writer.WriteNumberValue(Math.Round(value, a < 1 ? 6 : a < 100 ? 4 : 2));
            }
        }
    }
}
