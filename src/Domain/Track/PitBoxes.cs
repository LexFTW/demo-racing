using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain.Track;

/// <summary>
/// Each team's pit box along the pit lane: where its cars stop in a race and where they sit in practice
/// and qualifying. Both cars of a team share it (as in F1), so a second car waits if its teammate is still
/// being serviced. The boxes are a box length apart, centred on <see cref="PitLaneDefinition.CenterProgress"/>
/// and kept inside the straight part of the lane; the order (the teams' own, like the stands on the pit wall) is the same for the simulation and
/// the 3D view, on the client and on the server.
/// </summary>
public static class PitBoxes
{
    /// <summary>Distance between two boxes, in track units (one bay of two garages, a car and its crew).</summary>
    public const double SpacingUnits = 46;

    /// <summary>Team id → lap fraction of its box.</summary>
    public static IReadOnlyDictionary<string, double> Layout(TrackDefinition track, IEnumerable<string> teamIds)
    {
        var pit = track.PitLane;
        var teams = teamIds.Distinct().OrderBy(t => Order(track.Id, t)).ThenBy(t => t, StringComparer.Ordinal).ToList();
        var boxes = new Dictionary<string, double>();
        if (teams.Count == 0) return boxes;
        double span = Fwd(pit.EntryProgress, pit.ExitProgress);
        // The straight part of the lane: away from the entry and exit tapers.
        double first = pit.EntryProgress + span * 0.26, last = pit.ExitProgress - span * 0.26;
        double room = Math.Max(0, Fwd(first, last));
        double step = Math.Min(SpacingUnits / Math.Max(1, track.Length), teams.Count > 1 ? room / (teams.Count - 1) : room);
        double half = step * (teams.Count - 1) / 2;
        // Centred on the lane's centre, shifted to stay inside the straight part.
        double start = Fwd(first, pit.CenterProgress) - half;
        start = Math.Clamp(start, 0, Math.Max(0, room - 2 * half));
        for (int k = 0; k < teams.Count; k++) boxes[teams[k]] = Wrap(first + start + k * step);
        return boxes;
    }

    /// <summary>
    /// Circuits whose garages are known from the real race, from the start of the pit lane. Madring 2026: McLaren
    /// and Mercedes in the open, three teams in each of two IFEMA halls, and three more in the open at the far end.
    /// </summary>
    private static readonly Dictionary<string, string[]> RealOrders = new()
    {
        ["madring-circuit"] = new[] { "mclaren", "mercedes", "redbull", "ferrari", "williams", "racingbulls", "astonmartin", "haas", "audi", "alpine", "cadillac" },
    };

    /// <summary>The teams in the order of their garages at a circuit.</summary>
    public static IReadOnlyList<Team> TeamsInOrder(string trackId) => Teams.All.OrderBy(t => Order(trackId, t.Id)).ToList();

    private static int Order(string trackId, string teamId)
    {
        if (RealOrders.TryGetValue(trackId, out var real) && Array.IndexOf(real, teamId) is >= 0 and var at) return at;
        for (int i = 0; i < Teams.All.Count; i++) if (Teams.All[i].Id == teamId) return i;
        return int.MaxValue;
    }

    private static double Fwd(double from, double to) { double d = to - from; return d < 0 ? d + 1 : d; }
    private static double Wrap(double p) => p - Math.Floor(p);
}
