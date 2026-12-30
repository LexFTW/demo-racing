using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;
using DemoRacing.Domain.Track;
using DemoRacing.Simulation;

namespace DemoRacing.Online;

/// <summary>
/// The live Grand Prix weekend online: at the race hour the server runs one weekend for the whole league
/// (free practice, qualifying and the race, one after another, at a fixed speed and without pauses) and
/// sends every manager the same cars a few times a second (<see cref="LiveFrame"/>). Each manager gives
/// orders to his own cars (<see cref="LiveCommand"/>); the AI runs the cars of whoever isn't there, from the
/// moment he goes until the moment he is back. At the flag the server saves the result, the same for everyone.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>Server ticks a second (as <see cref="RaceEngine.TickIntervalSeconds"/>).</summary>
    public const int LiveTicksPerSecond = 30;

    /// <summary>Simulation speed of each session online: real time, fixed (nobody can pause or speed up the others).</summary>
    public static int LiveSpeed(SessionType s) => 1;

    /// <summary>A frame every 3 ticks (10 a second); every 4 s a full one.</summary>
    private const int FrameEvery = 3;
    private const int FullEvery = 120;
    private const int PracticeBreakSeconds = 30;
    private const int SegmentBreakSeconds = 20;
    private const int StrategySeconds = 45;
    /// <summary>A manager drives his cars while he has been in the lobby or the weekend this recently; then the AI does.</summary>
    private static readonly TimeSpan LivePresence = TimeSpan.FromSeconds(45);

    private sealed class LiveWeekend
    {
        public required LeagueResponse League;
        public required int Round;
        public required TrackDefinition Track;
        public required uint Seed;
        public required Dictionary<string, List<string>> Lineup;
        public required Dictionary<string, Dictionary<string, int>> Trained;
        public Dictionary<string, double>? Pace;
        public Dictionary<string, CarTraits>? Traits;
        public double SkillScale;
        public Dictionary<string, MechanicalFailure>? Failures;
        public Dictionary<string, double>? FuelEfficiency;
        public Dictionary<string, CarCrew>? Crew;
        /// <summary>League team id → team id, of the teams with a manager.</summary>
        public required Dictionary<string, string> Managed;
        /// <summary>Team id → last time its manager was seen (lobby or weekend).</summary>
        public Dictionary<string, DateTime> Seen = new();
        /// <summary>Teams whose manager is there now (he drives; the AI runs the rest).</summary>
        public HashSet<string> Humans = new();
        /// <summary>Someone came or went: the next frame is a full one, so every phone knows at once.</summary>
        public bool FullNext;
        public SessionType Stage = SessionType.Practice;
        public RaceEngine Engine = null!;
        public RaceSnapshot? Last;
        public long Tick;
        public readonly List<RaceEvent> Pending = new();
        public IReadOnlyList<string>? Grid;
        public IReadOnlyDictionary<string, double>? Setup;
        public IReadOnlyDictionary<string, IReadOnlyList<TyreSet>>? TyreSets;
        /// <summary>The weekend's tyre picture: rubber and practice data across the sessions.</summary>
        public TyreWeekend? Tyres;
        public int BreakTicks;
        public string? BreakText;
        public Action? AfterBreak;
        public bool Done;
        public int DoneTicks;
        /// <summary>The result, computed at the flag, to save once the weekend's drivers are off the grid.</summary>
        public List<RaceEntry>? Result;
    }

    private readonly Dictionary<string, LiveWeekend> _live = new();
    private int _liveScheduleTicks;

    /// <summary>A live weekend of that round is being run now (its result isn't in yet).</summary>
    private bool LiveRunning(string leagueId, int round) => _live.TryGetValue(leagueId, out var w) && !w.Done && w.Round == round;

    /// <summary>
    /// Server loop (30 times a second): starts the weekends due and advances the ones running by
    /// <paramref name="ticks"/> ticks (more than one when the loop fell behind).
    /// </summary>
    public void TickLive(int ticks)
    {
        if (!Online || ticks <= 0) return;
        _liveScheduleTicks += ticks;
        if (_liveScheduleTicks >= LiveTicksPerSecond)
        {
            _liveScheduleTicks = 0;
            foreach (var league in _s.Leagues.Where(l => l.Status == LeagueStatus.Season && !(_live.TryGetValue(l.Id, out var x) && !x.Done)).ToList())
            {
                var tl = Timeline(league, null);
                if (tl is { RaceToday: true, RaceStartsIn: <= 0, NextGpRound: { } round }) StartLive(league, round);
            }
        }
        foreach (var w in _live.Values.ToList()) StepLive(w, ticks);
    }

    private void StartLive(LeagueResponse league, int round)
    {
        var teams = _s.LeagueTeams.Where(t => t.LeagueId == league.Id).ToList();
        var managed = teams.Where(t => t.AssignedPlayerId != null && _s.Users.FirstOrDefault(u => u.Id == t.AssignedPlayerId) is { IsBot: false })
            .ToDictionary(t => t.Id, t => t.TeamId);
        var seen = new Dictionary<string, DateTime>();
        if (_lobbies.TryGetValue(league.Id, out var lobby) && lobby.Round == round)
            foreach (var (leagueTeamId, seat) in lobby.Teams)
                if (managed.TryGetValue(leagueTeamId, out var teamId)) seen[teamId] = seat.Seen;
        // Nobody came: no need to run it live, the AI races it now.
        if (!seen.Values.Any(at => Clock() - at < LivePresence))
        {
            AutoRace(league);
            Commit();
            return;
        }
        // Whatever the managers didn't decide before the start goes with its default.
        ExpireMessages(league, preOfNextRace: true);
        FillEmptySeats(league);
        string trackId = league.Calendar[round - 1];
        var track = TrackLibrary.Get(trackId);
        var era = Eras.Get(league.EraId);
        var cars = GetLeagueCars(league.Id).Result.Value;
        uint seed = LeagueRaceSetup.Seed(round) ^ (uint)(Roll(league.Id) * 1e9);
        var w = new LiveWeekend
        {
            League = league, Round = round, Track = track, Seed = seed,
            Lineup = teams.ToDictionary(t => t.TeamId, t => t.DriverIds.ToList()),
            Trained = TrainedOf(league.Id),
            Pace = LeagueRaceSetup.Pace(cars, era, track),
            Traits = LeagueRaceSetup.Traits(cars, era),
            SkillScale = era.DriverScale,
            Failures = LeagueRaceSetup.Failures(cars, seed, track.RaceLaps),
            Crew = LeagueRaceSetup.Crew(cars),
            FuelEfficiency = LeagueRaceSetup.FuelEfficiency(cars),
            TyreSets = LeagueRaceSetup.WeekendSets(cars, track.TyreEnergy),
            Managed = managed,
            Seen = seen,
        };
        _live[league.Id] = w;
        WithContext(w, () => NewSession(w, SessionType.Practice));
        Commit();
        Publish(league.Id, "LiveStarted", new { round, trackId });
    }

    /// <summary>Runs <paramref name="run"/> with the weekend's drivers and cars on the grid (the rules read them globally).</summary>
    private static void WithContext(LiveWeekend w, Action run)
    {
        var (prevCars, prevSkill, prevTraits, prevGrid) = (Teams.CarOverride, Drivers.SkillScale, Teams.Traits, Drivers.Save());
        try
        {
            Drivers.UseLineup(w.Lineup, w.Trained);
            Teams.CarOverride = w.Pace;
            Teams.Traits = w.Traits;
            Drivers.SkillScale = w.SkillScale;
            run();
        }
        finally
        {
            Teams.CarOverride = prevCars;
            Drivers.SkillScale = prevSkill;
            Teams.Traits = prevTraits;
            Drivers.Restore(prevGrid);
        }
    }

    /// <summary>A manager is at his pit wall, or has left it to the AI: at once, whatever the session is doing.</summary>
    private static void SetPresent(LiveWeekend w, string team, bool present)
    {
        if (present ? !w.Humans.Add(team) : !w.Humans.Remove(team)) return;
        w.FullNext = true;
        WithContext(w, () => w.Engine.SetManagerPresent(team, present));
    }

    /// <summary>Starts a session: the managers here now drive their cars, the AI the rest.</summary>
    private void NewSession(LiveWeekend w, SessionType stage)
    {
        w.Stage = stage;
        w.Tick = 0;
        w.Humans = w.Seen.Where(kv => Clock() - kv.Value < LivePresence).Select(kv => kv.Key).ToHashSet();
        bool race = stage == SessionType.Race;
        w.Engine = new RaceEngine(new RaceSimulationConfig(w.Seed + (uint)stage, w.Track.Id, w.Track.RaceLaps, "", stage,
            race ? w.Grid : null, stage == SessionType.Practice ? null : w.Setup, w.TyreSets, null, null,
            race ? w.Failures : null, w.Managed.Values.ToHashSet(), w.Crew, w.Tyres ??= new TyreWeekend(w.Seed, w.Track.TyreEnergy), w.FuelEfficiency,
            w.Managed.Values.Where(t => !w.Humans.Contains(t)).ToHashSet(), Eras.Get(w.League.EraId).Race), w.Track);
        w.Engine.SetSpeed(LiveSpeed(stage));
        w.Engine.SnapshotPublished += s => w.Last = s;
        w.Engine.EventRaised += e => w.Pending.Add(e);
        if (race)
        {
            // The strategy window: the managers pick their starting tyres and plan, then the lights.
            w.Engine.PublishPreview();
            Break(w, StrategySeconds, "La carrera sale en", () => w.Engine.Start());
        }
        else w.Engine.Start();
        Frame(w, true);
    }

    private static void Break(LiveWeekend w, int seconds, string text, Action then)
    {
        w.BreakTicks = seconds * LiveTicksPerSecond;
        w.BreakText = text;
        w.AfterBreak = then;
    }

    private void StepLive(LiveWeekend w, int ticks)
    {
        if (w.Done)
        {
            // Kept a little while for whoever is still watching the podium, then gone.
            if ((w.DoneTicks += ticks) > 10 * 60 * LiveTicksPerSecond) _live.Remove(w.League.Id);
            return;
        }
        // Gone quiet (no signal, the game closed): the AI takes his cars.
        foreach (var team in w.Humans.Where(t => !w.Seen.TryGetValue(t, out var at) || Clock() - at >= LivePresence).ToList()) SetPresent(w, team, false);
        WithContext(w, () =>
        {
            for (int i = 0; i < ticks && !w.Done; i++)
            {
                if (w.BreakTicks > 0)
                {
                    if (--w.BreakTicks == 0)
                    {
                        var then = w.AfterBreak;
                        w.AfterBreak = null;
                        w.BreakText = null;
                        then?.Invoke();
                    }
                }
                else if (w.Engine.InIntermission)
                    Break(w, SegmentBreakSeconds, "La siguiente ronda de la clasificación empieza en", () => w.Engine.ContinueSession());
                else if (w.Engine.IsFinished)
                    EndSession(w);
                else
                    w.Engine.Tick();
                if (w.Done) break;
                w.Tick++;
                if (w.Tick % FrameEvery == 0)
                {
                    bool full = w.FullNext || w.Tick % FullEvery == 0;
                    w.FullNext = false;
                    Frame(w, full);
                }
            }
        });
        if (w.Result is { } entries)
        {
            w.Result = null;
            var r = SubmitRaceResult(w.League.Id, new RaceResultRequest { Round = w.Round, TrackId = w.Track.Id, Entries = entries }).Result;
            Frame(w, true);
            if (r.IsFailure) Publish(w.League.Id, "LiveFailed", new { round = w.Round, message = r.Error?.Message });
        }
    }

    private void EndSession(LiveWeekend w)
    {
        switch (w.Stage)
        {
            case SessionType.Practice:
                w.Setup = w.Engine.SetupByCar();
                w.TyreSets = w.Engine.TyreSetsByCar();
                Break(w, PracticeBreakSeconds, "La clasificación empieza en", () => NewSession(w, SessionType.Qualifying));
                break;
            case SessionType.Qualifying:
                w.Grid = w.Engine.Classification();
                w.Setup = w.Engine.SetupByCar();
                w.TyreSets = w.Engine.TyreSetsByCar();
                NewSession(w, SessionType.Race);
                break;
            default:
                SaveLiveResult(w);
                break;
        }
    }

    /// <summary>The flag: the result goes into the league (points and race finances), the same for every manager.</summary>
    private void SaveLiveResult(LiveWeekend w)
    {
        var snapshot = w.Last!;
        var entries = snapshot.Cars.OrderBy(c => c.Position).Select((c, i) =>
        {
            var parts = c.CarId.Split('-');
            string team = string.Join('-', parts[..^1]);
            int slot = int.TryParse(parts[^1], out var s) ? s : 1;
            string key = w.Lineup.TryGetValue(team, out var ds) && ds.Count >= slot ? ds[slot - 1] : Drivers.KeyOf(Drivers.Get(c.DriverId));
            return new RaceEntry
            {
                CarId = c.CarId, TeamId = c.TeamId, DriverId = key, Position = i + 1, Retired = c.Retired,
                PitStops = c.PitStopCount, FailedPart = c.Retired ? c.FailedPart : null,
            }.WithStats(c);
        }).ToList();
        foreach (var dup in entries.GroupBy(e => e.DriverId).Where(g => g.Count() > 1).SelectMany(g => g.Skip(1))) dup.DriverId = "car-" + dup.CarId;
        w.Result = entries;
        w.Done = true;
    }

    private void Frame(LiveWeekend w, bool full)
    {
        if (BuildFrame(w, full, true) is { } f) Publish(w.League.Id, "LiveFrame", f, LiveJson.Options);
    }

    private LiveFrame? BuildFrame(LiveWeekend w, bool full, bool takeEvents)
    {
        var s = w.Last;
        if (s == null) return null;
        var f = new LiveFrame
        {
            LeagueId = w.League.Id, Round = w.Round, TrackId = w.Track.Id, Stage = LiveStage.Of(w.Stage), Tick = w.Tick, Full = full,
            Status = s.Status, Lap = s.CurrentLap, TotalLaps = s.TotalLaps, Elapsed = s.ElapsedSeconds, StartLights = s.StartLights,
            Speed = s.SimulationSpeed, Running = w.Engine.IsRunning, Session = s.Session, SafetyCar = s.SafetyCar,
            Weather = s.Weather, Break = w.BreakText, BreakEndsIn = (w.BreakTicks + LiveTicksPerSecond - 1) / LiveTicksPerSecond,
            HumanTeams = w.Humans.ToList(), Done = w.Done,
        };
        foreach (var c in s.Cars)
        {
            f.CarIds.Add(c.CarId);
            var flags = (c.PitLane ? LiveCarFlags.PitLane : 0) | (c.InGarage ? LiveCarFlags.InGarage : 0) | (c.Retired ? LiveCarFlags.Retired : 0)
                | (c.Status == CarStatus.Finished ? LiveCarFlags.Finished : 0) | (c.OffTrack ? LiveCarFlags.OffTrack : 0) | (c.Limping ? LiveCarFlags.Limping : 0)
                | (c.BlueFlag ? LiveCarFlags.BlueFlag : 0) | (c.OvertakeActive ? LiveCarFlags.Overtake : 0) | (c.Passing ? LiveCarFlags.Passing : 0)
                | (c.Defending ? LiveCarFlags.Defending : 0) | (c.Eliminated ? LiveCarFlags.Eliminated : 0) | (c.PitRequested ? LiveCarFlags.PitRequested : 0);
            double[] car = { c.Position, c.Lap, c.Progress, c.Lateral, c.Speed, c.GapToLeader, c.GapToCarAhead, (double)flags, (double)c.Mistake, c.Contacts, c.ContactForce };
            // (At its box: how long it stops and what fuel it takes, for the crew.)
            f.Cars.Add(c.PitStopSeconds > 0 ? car.Concat(new[] { c.PitStopSeconds, c.RefuelKg, (double)c.NextCompound }).ToArray() : car);
        }
        if (full)
        {
            f.States = s.Cars.ToList();
            f.Teams = w.Humans.Select(team => new LiveTeamState
            {
                TeamId = team,
                Cars = s.Cars.Where(c => c.TeamId == team).Select(c =>
                {
                    var orders = w.Engine.PlayerOrders(c.CarId);
                    return new LiveCarOrders
                    {
                        CarId = c.CarId, Mode = orders?.Mode ?? DriverMode.Normal, PitRequested = orders?.PitRequested ?? false,
                        Energy = w.Engine.PlayerEnergy(c.CarId) ?? EnergyMode.Balanced, Plan = w.Engine.Strategy(c.CarId)?.ToList(),
                        TyreSets = w.Engine.TyreSets(c.CarId).ToList(), Prep = w.Engine.OutLapPrep(c.CarId),
                        FuelLoad = c.FuelLoad, FuelSave = w.Engine.PlayerFuelSave(c.CarId) ?? false,
                    };
                }).ToList(),
            }).ToList();
        }
        else f.Weather = null;
        if (takeEvents && w.Pending.Count > 0)
        {
            f.Events = w.Pending.ToList();
            w.Pending.Clear();
        }
        return f;
    }

    /// <summary>On the device there's nothing to update against: the same protocol, no published build.</summary>
    public Task<ApiResult<VersionResponse>> GetVersion() => Done(ApiResult<VersionResponse>.Ok(new VersionResponse { Protocol = GameVersion.Protocol }));

    /// <summary>The live weekend's latest full frame (to join it halfway), or null if none is running.</summary>
    public Task<ApiResult<LiveFrame>> GetLive(string leagueId)
    {
        if (!_live.TryGetValue(leagueId, out var w) || w.Last == null) return Done(NotFound<LiveFrame>("Gran Premio en directo"));
        LiveFrame? frame = null;
        WithContext(w, () => frame = BuildFrame(w, true, false));
        return Done(frame != null ? ApiResult<LiveFrame>.Ok(frame) : NotFound<LiveFrame>("Gran Premio en directo"));
    }

    /// <summary>An order of a manager to one of his cars (or just "I'm here").</summary>
    public Task<ApiResult<bool>> SendLiveCommand(string leagueId, LiveCommand cmd)
    {
        if (!_live.TryGetValue(leagueId, out var w) || w.Done) return Done(NotFound<bool>("Gran Premio en directo"));
        if (!w.Managed.TryGetValue(cmd.LeagueTeamId, out var team)) return Done(Conflict<bool>("Ese equipo no lo lleva un manager"));
        w.Seen[team] = Clock();
        // Here (late, or back): his cars are his from this moment.
        SetPresent(w, team, true);
        if (cmd.Kind == "ping") return Done(ApiResult<bool>.Ok(true));
        if (w.Last?.Cars.FirstOrDefault(c => c.CarId == cmd.CarId) is not { } car || car.TeamId != team) return Done(Conflict<bool>("Ese coche no es tuyo"));
        bool ok = true;
        var e = w.Engine;
        WithContext(w, () =>
        {
            switch (cmd.Kind)
            {
                case "mode" when cmd.Mode is { } m: e.SetDriverMode(cmd.CarId, m); break;
                case "pit": e.RequestPit(cmd.CarId, cmd.Pit ?? true, cmd.Compound); break;
                case "energy" when cmd.Energy is { } en: e.SetEnergyMode(cmd.CarId, en); break;
                case "fuel-load" when cmd.Fuel is { } fl: ok = e.SetFuelLoad(cmd.CarId, fl); break;
                case "fuel-save": e.SetFuelSave(cmd.CarId, cmd.Save ?? true); break;
                case "priority": e.SetPriority(cmd.CarId, cmd.Priority ?? true); break;
                case "giveback": e.GiveBackPosition(cmd.CarId); break;
                case "strategy" when cmd.Stops != null: e.SetStrategy(cmd.CarId, cmd.Stops); break;
                case "start-tyre" when cmd.Compound is { } st: ok = e.SetStartingTyre(cmd.CarId, st); break;
                case "send-out" when cmd.Compound is { } so: ok = e.SendOut(cmd.CarId, so, cmd.NewSet ?? true); break;
                case "call-in": ok = e.CallIn(cmd.CarId); break;
                case "prep" when cmd.Prep is { } p: e.SetOutLapPrep(cmd.CarId, p); break;
                case "setup" when cmd.Setup is { } su: ok = e.SetSetup(cmd.CarId, su); break;
                default: ok = false; break;
            }
        });
        return Done(ok ? ApiResult<bool>.Ok(true) : Conflict<bool>("No se puede ahora"));
    }
}
