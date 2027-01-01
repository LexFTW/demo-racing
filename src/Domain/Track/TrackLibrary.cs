using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Domain.Track;

/// <summary>Builds every circuit once from the baked data and serves them by id.</summary>
public static class TrackLibrary
{
    public const string DefaultTrackId = "barcelona-circuit";

    private static Dictionary<string, TrackDefinition>? _tracks;

    /// <summary>Real lap lengths (m), used to give every bend its real radius for the speed profile.</summary>
    private static readonly Dictionary<string, double> RealLapMetres = new()
    {
        ["barcelona-circuit"] = 4657,
        ["bahrain-circuit"] = 5412,
        ["yasmarina-circuit"] = 5281,
        ["madring-circuit"] = 5470,
        ["brasil-circuit"] = 4309,
        ["silverstone-circuit"] = 5891,
        ["spa-circuit"] = 7004,
        ["austria-circuit"] = 4318,
        ["austin-circuit"] = 5513,
        ["monza-circuit"] = 5793,
        ["qiddiya-circuit"] = 7222,
        ["suzuka-circuit"] = 5807,
        ["melbourne-circuit"] = 5278,
    };

    public static IReadOnlyDictionary<string, TrackDefinition> All => _tracks ??= TrackData.All.AsParallel().AsOrdered().Select(Build).ToDictionary(t => t.Id);

    public static TrackDefinition Get(string id) => All.TryGetValue(id, out var track) ? track : All[DefaultTrackId];

    /// <summary>An F1 race distance (km).</summary>
    private const double RaceKm = 305;

    /// <summary>The real Grand Prix laps (Madring as announced); others by the rule.</summary>
    private static readonly Dictionary<string, int> RealRaceLaps = new()
    {
        ["melbourne-circuit"] = 58, ["bahrain-circuit"] = 57, ["monza-circuit"] = 53, ["barcelona-circuit"] = 66,
        ["austria-circuit"] = 71, ["silverstone-circuit"] = 52, ["spa-circuit"] = 44, ["madring-circuit"] = 57,
        ["brasil-circuit"] = 71, ["yasmarina-circuit"] = 58, ["austin-circuit"] = 56, ["suzuka-circuit"] = 53,
    };

    /// <summary>Real lap length (km) of the circuit.</summary>
    public static double RealLapKm(string id) => RealLapMetres.TryGetValue(id, out var m) ? m / 1000 : 5;

    /// <summary>Laps of the circuit's Grand Prix (see <see cref="TrackDefinition.RaceLaps"/>).</summary>
    public static int RaceLapsOf(string id) =>
        RealRaceLaps.TryGetValue(id, out var real) ? real :
        RealLapMetres.TryGetValue(id, out var m) ? (int)System.Math.Ceiling(RaceKm * 1000 / m) : 30;

    /// <summary>
    /// Tightest bend radius (track units) of the drawn layout: the inner kerb piece sits ~4.5 m inside the
    /// centre line, so anything tighter than ~6 m would squash the kit pieces.
    /// </summary>
    private const double MinRadiusTrackUnits = 62;

    /// <summary>Overtaking difficulty per circuit (see <see cref="TrackDefinition.OvertakingDifficulty"/>).</summary>
    private static readonly Dictionary<string, double> OvertakingDifficulty = new()
    {
        ["qiddiya-circuit"] = 0.35,     // wide, with three long straights; the rest twists through the city
        ["monza-circuit"] = 0.20,       // the longest straights on the calendar, each into a chicane
        ["suzuka-circuit"] = 0.60,       // narrow and flowing: only Turn 1 and the chicane are real chances
        ["barcelona-circuit"] = 0.70,    // dirty air through the long final sector
        ["madring-circuit"] = 0.55,
        ["austin-circuit"] = 0.35,      // the long back straight into Turn 12 and the climb to Turn 1
        ["silverstone-circuit"] = 0.40,
        ["austria-circuit"] = 0.35,
        ["melbourne-circuit"] = 0.45,    // the 2022 changes opened it up: four DRS zones, the lakeside run into T11
        ["brasil-circuit"] = 0.30,
        ["spa-circuit"] = 0.30,
        ["bahrain-circuit"] = 0.25,      // long straights into heavy braking zones
        ["yasmarina-circuit"] = 0.45,    // the 2021 changes helped: the long back straight into the chicane
    };

    /// <summary>Tyre energy per circuit (see <see cref="TrackDefinition.TyreEnergy"/>).</summary>
    private static readonly Dictionary<string, double> TyreEnergy = new()
    {
        ["qiddiya-circuit"] = 2,        // new asphalt, a long lap with every kind of corner, warm nights
        ["monza-circuit"] = -3,         // hardly any corners to load them, long straights to cool them
        ["suzuka-circuit"] = 7,          // the Esses, Spoon and 130R load them as much as Becketts
        ["madring-circuit"] = -5,
        ["austin-circuit"] = 5,         // bumpy, with the fast esses loading the tyres
        ["brasil-circuit"] = 0,
        ["austria-circuit"] = 1,
        ["melbourne-circuit"] = -4,      // a public park road, green and smooth at the start of the year
        ["spa-circuit"] = 3,
        ["bahrain-circuit"] = 4,         // abrasive, hot
        ["yasmarina-circuit"] = -3,      // smooth, cooling as the sun sets
        ["barcelona-circuit"] = 6,       // long loaded corners (turn 3)
        ["silverstone-circuit"] = 8,     // Maggots-Becketts: the tyres overheat
    };

    /// <summary>
    /// Circuits with their real run-off instead of one at every tight bend.
    /// </summary>
    private static readonly Dictionary<string, EscapeZoneDefinition[]> FixedEscapes = new()
    {
        // Qiddiya: run-offs at the heavy braking points and the fast corners; none on the Blade, it is a deck 70 m up.
        ["qiddiya-circuit"] = new[]
        {
            Escape(QiddiyaLandmarks.T2, 0.010, 0.008),
            Escape(QiddiyaLandmarks.T3, 0.010, 0.006),
            Escape(QiddiyaLandmarks.T7, 0.006, 0.004),
            Escape(QiddiyaLandmarks.T9, 0.010, 0.005),
            Escape(QiddiyaLandmarks.T11, 0.008, 0.006),
            Escape(QiddiyaLandmarks.T14, 0.008, 0.005),
            Escape(QiddiyaLandmarks.T18, 0.008, 0.008),
            Escape(QiddiyaLandmarks.T20, 0.008, 0.006),
        },
        // Monza: the run-offs of the two chicanes, the gravel of the Lesmos, Ascari and the Parabolica.
        ["monza-circuit"] = new[]
        {
            Escape(MonzaLandmarks.T1, 0.012, 0.004),
            Escape(MonzaLandmarks.T4, 0.012, 0.003),
            Escape(MonzaLandmarks.T6, 0.008, 0.008),
            Escape(MonzaLandmarks.T7, 0.006, 0.007),
            Escape(MonzaLandmarks.T8, 0.010, 0.005),
            Escape(MonzaLandmarks.T10, 0.005, 0.008),
            Escape(MonzaLandmarks.T11Apex, 0.018, 0.016),
        },
        // Suzuka: gravel outside the corners that have room for it; none by the bridge, where the road is on a deck.
        ["suzuka-circuit"] = new[]
        {
            Escape(SuzukaLandmarks.T1, 0.006, 0.006),
            Escape(SuzukaLandmarks.T2, 0.004, 0.010),
            Escape(SuzukaLandmarks.T7, 0.008, 0.012),
            Escape(SuzukaLandmarks.T8, 0.005, 0.006),
            Escape(SuzukaLandmarks.T9, 0.005, 0.003),
            Escape(SuzukaLandmarks.T11, 0.006, 0.005),
            Escape(SuzukaLandmarks.T13, 0.006, 0.006),
            Escape(SuzukaLandmarks.T14, 0.006, 0.008),
            Escape(SuzukaLandmarks.T15 + 0.030, 0.006, 0.010),
            Escape(SuzukaLandmarks.T16, 0.006, 0.003),
        },
        // Bahrain: the big asphalt run-offs at the heavy braking points and the fast corners.
        ["bahrain-circuit"] = new[]
        {
            Escape(BahrainLandmarks.T1, 0.010, 0.008),
            Escape(BahrainLandmarks.T4, 0.010, 0.008),
            Escape(BahrainLandmarks.T8, 0.010, 0.008),
            Escape(BahrainLandmarks.T10, 0.008, 0.008),
            Escape(BahrainLandmarks.T11, 0.010, 0.010),
            Escape(BahrainLandmarks.T13, 0.010, 0.010),
            Escape(BahrainLandmarks.T14, 0.008, 0.006),
        },
        // Madring: limited run-off (walls along the IFEMA streets): T1, T5, the T8 crest, the T10 chicane,
        // T13 after La Monumental, T17 and T20.
        ["madring-circuit"] = new[]
        {
            Escape(MadringLandmarks.T1, 0.008, 0.006),
            Escape(MadringLandmarks.T5, 0.008, 0.006),
            Escape(MadringLandmarks.T8, 0.008, 0.006),
            Escape(MadringLandmarks.T10, 0.008, 0.006),
            Escape(MadringLandmarks.T13, 0.008, 0.006),
            Escape(MadringLandmarks.T17, 0.006, 0.006),
            Escape(MadringLandmarks.T20, 0.008, 0.006),
        },
        // Red Bull Ring: run-offs at Niki Lauda (T1), Remus (T3), Schlossgold (T4), Rauch, Würth and the last two corners.
        ["austria-circuit"] = new[]
        {
            Escape(AustriaLandmarks.T1, 0.010, 0.008),
            Escape(AustriaLandmarks.T3, 0.010, 0.008),
            Escape(AustriaLandmarks.T4, 0.010, 0.008),
            Escape(AustriaLandmarks.T6, 0.012, 0.008),
            Escape(AustriaLandmarks.T7, 0.010, 0.008),
            Escape(AustriaLandmarks.T9, 0.012, 0.010),
            Escape(AustriaLandmarks.T10, 0.008, 0.006),
        },
        // Albert Park: gravel and tarmac at Turn 1, Turn 3, Turn 6, the hard Turn 11 at the end of the lakeside,
        // and the last corners onto the start straight.
        ["melbourne-circuit"] = new[]
        {
            Escape(MelbourneLandmarks.T1, 0.010, 0.008),
            Escape(MelbourneLandmarks.T3, 0.010, 0.008),
            Escape(MelbourneLandmarks.T6, 0.008, 0.006),
            Escape(MelbourneLandmarks.T11, 0.012, 0.008),
            Escape(MelbourneLandmarks.T13, 0.008, 0.006),
            Escape(MelbourneLandmarks.T15, 0.008, 0.006),
        },
        // COTA: the huge run-offs of a modern circuit: Turn 1, the end of the esses, the Turn 11 and 12 hairpins,
        // Turn 15, the triple-apex right and the last corner.
        ["austin-circuit"] = new[]
        {
            Escape(AustinLandmarks.T1, 0.012, 0.010),
            Escape(AustinLandmarks.T9, 0.008, 0.006),
            Escape(AustinLandmarks.T11, 0.010, 0.008),
            Escape(AustinLandmarks.T12, 0.014, 0.008),
            Escape(AustinLandmarks.T15, 0.010, 0.006),
            Escape(AustinLandmarks.T18, 0.010, 0.008),
            Escape(AustinLandmarks.T20, 0.008, 0.006),
        },
        // Yas Marina: run-offs at T1, the North Hairpin, the T6-T7 chicane, Turn 9 and the last two corners.
        ["yasmarina-circuit"] = new[]
        {
            Escape(YasMarinaLandmarks.T1, 0.008, 0.006),
            Escape(YasMarinaLandmarks.T5, 0.008, 0.008),
            Escape(YasMarinaLandmarks.T6, 0.008, 0.004),
            Escape(YasMarinaLandmarks.T9, 0.012, 0.010),
            Escape(YasMarinaLandmarks.T15, 0.006, 0.006),
            Escape(YasMarinaLandmarks.T16, 0.006, 0.004),
        },
        // Spa: run-offs at La Source, Raidillon, Les Combes, Malmedy, Rivage, Pouhon, Fagnes, Stavelot and the Bus Stop.
        ["spa-circuit"] = new[]
        {
            Escape(SpaLandmarks.LaSource, 0.006, 0.006),
            Escape(SpaLandmarks.Raidillon, 0.006, 0.008),
            Escape(SpaLandmarks.LesCombes, 0.008, 0.006),
            Escape(SpaLandmarks.Rivage, 0.008, 0.006),
            Escape(SpaLandmarks.Pouhon, 0.010, 0.010),
            Escape(SpaLandmarks.Fagnes, 0.006, 0.006),
            Escape(SpaLandmarks.Stavelot, 0.008, 0.008),
            Escape(SpaLandmarks.BusStop, 0.008, 0.004),
        },
        // Barcelona: gravel and tarmac run-offs at T1, T3, Repsol, Seat, Campsa, La Caixa, T12 and the final corner.
        ["barcelona-circuit"] = new[]
        {
            Escape(BarcelonaLandmarks.T1, 0.010, 0.008),
            Escape(BarcelonaLandmarks.T3, 0.014, 0.014),
            Escape(BarcelonaLandmarks.T4, 0.012, 0.010),
            Escape(BarcelonaLandmarks.T5, 0.010, 0.008),
            Escape(BarcelonaLandmarks.T9, 0.010, 0.010),
            Escape(BarcelonaLandmarks.T10, 0.010, 0.008),
            Escape(BarcelonaLandmarks.T12, 0.010, 0.010),
            Escape(BarcelonaLandmarks.T14, 0.010, 0.008),
        },
        // Silverstone: the big run-offs of the airfield, one per corner (wide tarmac at Village, the Loop,
        // Brooklands, Luffield, Copse, Stowe, Vale and Club).
        ["silverstone-circuit"] = new[]
        {
            Escape(SilverstoneLandmarks.Village, 0.009, 0.007),
            Escape(SilverstoneLandmarks.Loop, 0.009, 0.008),
            Escape(SilverstoneLandmarks.Brooklands, 0.008, 0.008),
            Escape(SilverstoneLandmarks.Luffield, 0.012, 0.012),
            Escape(SilverstoneLandmarks.Copse, 0.010, 0.010),
            Escape(SilverstoneLandmarks.Stowe, 0.011, 0.010),
            Escape(SilverstoneLandmarks.Vale, 0.007, 0.005),
            Escape(SilverstoneLandmarks.Club, 0.010, 0.010),
        },
    };

    private static EscapeZoneDefinition Escape(double apex, double before, double after) => new(apex, (apex - before + 1) % 1, (apex + after) % 1);

    /// <summary>
    /// Climate per circuit at its calendar date and session time (chance of rain in a session, heavy share,
    /// changeability, air temperature), from each venue's weather record on race weekends.
    /// </summary>
    private static readonly Dictionary<string, WeatherProfile> Climate = new()
    {
        ["bahrain-circuit"] = new(0.03, 0.20, 0.15, 27),     // desert at night: rain is a once-a-decade event
        ["qiddiya-circuit"] = new(0.05, 0.30, 0.20, 25),     // Riyadh on an April night: dry, the odd spring storm
        ["yasmarina-circuit"] = new(0.02, 0.20, 0.10, 26),   // Abu Dhabi in December, from sunset into the night: dry
        ["madring-circuit"] = new(0.10, 0.35, 0.35, 28),     // Madrid in September: dry, the odd storm
        ["barcelona-circuit"] = new(0.15, 0.25, 0.35, 24),   // June showers now and then
        ["suzuka-circuit"] = new(0.35, 0.40, 0.55, 15),      // the end of March: cool, rain off the Pacific every third weekend or so
        ["monza-circuit"] = new(0.12, 0.40, 0.40, 26),       // the end of summer in Lombardy: hot, the odd storm (2008, 2017 qualifying)
        ["austin-circuit"] = new(0.12, 0.40, 0.40, 26),      // Texas in October: warm, the odd thunderstorm
        ["austria-circuit"] = new(0.32, 0.50, 0.65, 23),
        ["melbourne-circuit"] = new(0.22, 0.35, 0.50, 22),   // early autumn in Melbourne: four seasons in a day     // afternoon thunderstorms in the Styrian hills
        ["silverstone-circuit"] = new(0.38, 0.30, 0.65, 19), // British summer: light rain that comes and goes
        ["brasil-circuit"] = new(0.45, 0.50, 0.75, 21),      // Interlagos in November: tropical downpours
        ["spa-circuit"] = new(0.52, 0.40, 0.85, 17),         // the Ardennes: wet on one side of the lap, dry on the other
    };

    /// <summary>Circuits whose pit lane and DRS zone are set by hand (the automatic placement looks for the
    /// straightest stretch, which is not always the start straight).</summary>
    private static readonly Dictionary<string, (PitLaneDefinition Pit, DrsZone[] Drs)> Fixed = new()
    {
        // Qiddiya: pit lane outside the main straight, in after the last corner, out at the foot of the Blade.
        // Overtaking up the main straight into the Blade, up the back straight to Turn 9 and along the park.
        ["qiddiya-circuit"] = (
            new PitLaneDefinition(QiddiyaLandmarks.PitEntry, QiddiyaLandmarks.PitExit, (QiddiyaLandmarks.PitEntry + 1 + QiddiyaLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(QiddiyaLandmarks.LastCornerExit + 0.008, QiddiyaLandmarks.T1 - 0.018),
                new DrsZone(QiddiyaLandmarks.T8Exit + 0.008, QiddiyaLandmarks.BackStraightEnd - 0.010),
                new DrsZone(QiddiyaLandmarks.T18Exit + 0.008, QiddiyaLandmarks.ParkStraightEnd - 0.010),
            }),
        // Monza: pit lane on the infield of the start straight, in after the Parabolica, out before the first chicane.
        // Overtaking on the start straight, from Lesmo to Ascari and down the back straight.
        ["monza-circuit"] = (
            new PitLaneDefinition(MonzaLandmarks.PitEntry, MonzaLandmarks.PitExit, (MonzaLandmarks.PitEntry + 1 + MonzaLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(MonzaLandmarks.LastCornerExit + 0.006, MonzaLandmarks.T1 - 0.016),
                new DrsZone(MonzaLandmarks.SerraglioStart + 0.010, MonzaLandmarks.T8 - 0.014),
                new DrsZone(MonzaLandmarks.BackStraightStart + 0.010, MonzaLandmarks.BackStraightEnd - 0.008),
            }),
        // Suzuka: pit lane on the inside of the start straight, in out of the last corner, out before Turn 1.
        // Overtaking on the start straight and along the back straight, from Spoon to the bridge.
        ["suzuka-circuit"] = (
            new PitLaneDefinition(SuzukaLandmarks.PitEntry, SuzukaLandmarks.PitExit, (SuzukaLandmarks.PitEntry + 1 + SuzukaLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(SuzukaLandmarks.LastCornerExit + 0.006, SuzukaLandmarks.T1 - 0.014),
                new DrsZone(SuzukaLandmarks.T14Exit + 0.010, SuzukaLandmarks.BackStraightEnd - 0.004),
            }),
        // Bahrain: pit lane along the main straight on the infield side (paddock and Sakhir tower behind),
        // in after Turn 15, out before Turn 1. Overtaking on the main straight, to Turn 4 and to Turn 11.
        ["bahrain-circuit"] = (
            new PitLaneDefinition(BahrainLandmarks.PitEntry, BahrainLandmarks.PitExit, (BahrainLandmarks.PitEntry + 1 + BahrainLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(BahrainLandmarks.LastCornerExit + 0.008, BahrainLandmarks.T1 - 0.02),
                new DrsZone(BahrainLandmarks.Straight2Start + 0.004, BahrainLandmarks.Straight2End - 0.004),
                new DrsZone(BahrainLandmarks.Straight3Start + 0.008, BahrainLandmarks.Straight3End - 0.006),
            }),
        // Madring: the long pit lane along the main straight on the infield side, garages in the IFEMA halls;
        // in after Turn 22, out before Turn 1. Overtaking on the main straight and along Hortaleza to Turn 5.
        ["madring-circuit"] = (
            new PitLaneDefinition(MadringLandmarks.PitEntry, MadringLandmarks.PitExit, (MadringLandmarks.PitEntry + 1 + MadringLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(MadringLandmarks.LastCornerExit + 0.006, MadringLandmarks.T1 - 0.008),
                new DrsZone(MadringLandmarks.HortalezaStart + 0.006, MadringLandmarks.HortalezaEnd - 0.008),
            }),
        // Yas Marina: pit lane along the main straight, in after Turn 16, out before Turn 1 (the real exit dives
        // under the track in a tunnel to rejoin on the far side; an offset lane can't cross the track).
        // Overtaking on the main straight and the long back straight into the T6-T7 chicane.
        ["yasmarina-circuit"] = (
            new PitLaneDefinition(YasMarinaLandmarks.PitEntry, YasMarinaLandmarks.PitExit, (YasMarinaLandmarks.PitEntry + 1 + YasMarinaLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(YasMarinaLandmarks.LastCornerExit + 0.006, YasMarinaLandmarks.T1 - 0.010),
                new DrsZone(YasMarinaLandmarks.BackStraightStart + 0.010, YasMarinaLandmarks.BackStraightEnd - 0.010),
            }),
        // Red Bull Ring: pit lane on the infield of the main straight, in after Turn 10, out before Turn 1 (the
        // real exit joins after it, inside the bend). Three overtaking straights: the main straight, the long
        // climb from Turn 1 to Remus and the run down to Schlossgold.
        ["austria-circuit"] = (
            new PitLaneDefinition(AustriaLandmarks.PitEntry, AustriaLandmarks.PitExit, (AustriaLandmarks.PitEntry + 1 + AustriaLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(AustriaLandmarks.T10Exit + 0.008, AustriaLandmarks.T1 - 0.016),
                new DrsZone(AustriaLandmarks.T1Exit + 0.010, AustriaLandmarks.T3 - 0.022),
                new DrsZone(AustriaLandmarks.T3Exit + 0.010, AustriaLandmarks.T4 - 0.024),
            }),
        // Albert Park: pit lane on the lake side of the start straight, in after the last corner, out before
        // Turn 1 (the real one joins after Turn 2; an offset lane through T1-T2 would wiggle with them). DRS on
        // the start straight, down to Turn 3, along the lakeside and into Turn 11.
        ["melbourne-circuit"] = (
            new PitLaneDefinition(MelbourneLandmarks.PitEntry, MelbourneLandmarks.PitExit, (MelbourneLandmarks.PitEntry + 1 + MelbourneLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(MelbourneLandmarks.T15Exit + 0.006, MelbourneLandmarks.T1 - 0.012),
                new DrsZone(MelbourneLandmarks.T2Exit + 0.008, MelbourneLandmarks.T3 - 0.016),
                new DrsZone(MelbourneLandmarks.LakesideStart + 0.006, MelbourneLandmarks.T9 - 0.010),
                new DrsZone(MelbourneLandmarks.T10Exit + 0.010, MelbourneLandmarks.T11 - 0.016),
            }),
        // COTA: pit lane on the infield of the start straight, in after Turn 20, out before Turn 1 (the real
        // exit joins after it). Overtaking on the start straight up to Turn 1 and the long back straight into Turn 12.
        ["austin-circuit"] = (
            new PitLaneDefinition(AustinLandmarks.PitEntry, AustinLandmarks.PitExit, (AustinLandmarks.PitEntry + 1 + AustinLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(AustinLandmarks.LastCornerExit + 0.008, AustinLandmarks.T1 - 0.014),
                new DrsZone(AustinLandmarks.BackStraightStart + 0.010, AustinLandmarks.BackStraightEnd - 0.010),
            }),
        // Spa: pit lane on the infield of the start straight, out before La Source (the real exit loops inside
        // the hairpin, which an offset lane can't follow). In just after the Bus Stop: the real entry leaves at
        // the chicane, but an offset lane there wiggles with it and drags the pit building into the corner.
        // Overtaking on the Kemmel straight and into La Source.
        ["spa-circuit"] = (
            new PitLaneDefinition(SpaLandmarks.BusStopExit + 0.002, SpaLandmarks.PitExit, (SpaLandmarks.BusStopExit + 0.002 + 1 + SpaLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(SpaLandmarks.BusStopExit + 0.006, SpaLandmarks.LaSource - 0.012),
                new DrsZone(SpaLandmarks.KemmelStart + 0.010, SpaLandmarks.KemmelEnd - 0.008),
            }),
        // Barcelona: pit lane along the main straight on the infield side, in at the final corner, out before T1.
        // Overtaking on the main straight and the back straight down to La Caixa.
        ["barcelona-circuit"] = (
            new PitLaneDefinition(BarcelonaLandmarks.PitEntry, BarcelonaLandmarks.PitExit, (BarcelonaLandmarks.PitEntry + 1 + BarcelonaLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(BarcelonaLandmarks.LastCornerExit + 0.006, BarcelonaLandmarks.T1 - 0.018),
                new DrsZone(BarcelonaLandmarks.BackStraightStart + 0.006, BarcelonaLandmarks.BackStraightEnd - 0.002),
            }),
        // The Wing: pit lane alongside the Hamilton Straight, in at Club, out at Abbey/Farm. Overtaking straights:
        // Wellington (Aintree to Brooklands) and Hamilton (Club to Abbey).
        ["silverstone-circuit"] = (
            new PitLaneDefinition(SilverstoneLandmarks.PitEntry, SilverstoneLandmarks.PitExit, (SilverstoneLandmarks.PitEntry + 1 + SilverstoneLandmarks.PitExit) / 2 % 1),
            new[]
            {
                new DrsZone(SilverstoneLandmarks.WellingtonStart + 0.012, SilverstoneLandmarks.WellingtonEnd - 0.01),
                new DrsZone(SilverstoneLandmarks.ClubExit + 0.004, 0.004),
            }),
    };

    /// <summary>Circuits whose pit building stands in the infield (Silverstone's Wing, inside the Hamilton Straight).</summary>
    /// <summary>
    /// Banked corners: the road tilts up towards the outside of the bend, by <c>Slope</c> (rise over run, so
    /// 0.24 = 24 %) between <c>From</c> and <c>To</c>, easing in and out over the first and last fifth.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (double From, double To, double Slope)[]> BankedTurns =
        new Dictionary<string, (double, double, double)[]>
        {
            // La Monumental (Turn 12): 550 m of banking at up to 24 %, the FIA maximum.
            ["madring-circuit"] = new[] { (MadringLandmarks.MonumentalEntry - 0.006, MadringLandmarks.MonumentalExit + 0.004, 0.24) },
        };

    private static readonly HashSet<string> InfieldPits = new() { "silverstone-circuit", "barcelona-circuit", "bahrain-circuit", "spa-circuit", "madring-circuit", "austria-circuit", "melbourne-circuit", "austin-circuit", "monza-circuit", "suzuka-circuit" };

    /// <summary>Narrow street circuits allow tighter bends (their road is narrower, so the inner kerb fits).</summary>
    private static readonly Dictionary<string, double> MinRadiusFor = new()
    {
        ["qiddiya-circuit"] = 30,       // the mapped layout: the Blade and Turns 9 and 11 are hairpins
        ["suzuka-circuit"] = 22,        // real GPS layout: the hairpin and the chicane are tight
        ["monza-circuit"] = 30,         // real GPS layout: the two chicanes are tight
        ["silverstone-circuit"] = 40,   // real GPS layout: the Loop and Vale are tight
        ["barcelona-circuit"] = 40,     // real GPS layout
        ["bahrain-circuit"] = 32,       // real GPS layout
        ["yasmarina-circuit"] = 30,     // real GPS layout: the North Hairpin and the hotel section are tight
        ["spa-circuit"] = 30,
        ["austria-circuit"] = 30,       // real GPS layout: Remus and Schlossgold are tight hairpins
        ["melbourne-circuit"] = 30,     // real GPS layout: Turns 1, 3 and 11 are tight
        ["austin-circuit"] = 30,        // real GPS layout: the Turn 1, 11 and 12 hairpins are tight
        ["madring-circuit"] = 30,       // real GPS layout: T2, the T5-T6 chicane and T20 are tight           // real GPS layout: La Source and the Bus Stop are tight
    };

    /// <summary>
    /// Grid slot spacing where the straight behind the line is too short for the usual 26 units (22 cars):
    /// Spa's line sits ~360 m after the Bus Stop, so the back rows were painted in the chicane.
    /// </summary>
    private static readonly Dictionary<string, double> GridSlotFor = new()
    {
        ["spa-circuit"] = 19,
        ["suzuka-circuit"] = 19,        // the last corner comes ~280 m before the line
    };

    /// <summary>Track units between grid slots on this circuit (two columns, staggered).</summary>
    public static double GridSlotUnits(string trackId) => GridSlotFor.TryGetValue(trackId, out var v) ? v : Simulation.RaceEngine.GridSlotTrackUnits;

    /// <summary>Track units the starting grid needs behind the line (20 slots plus a margin).</summary>
    private const double GridLengthTrackUnits = 22 * 26 + 80; // up to 22 cars (11 teams)

    /// <summary>
    /// Moves the start/finish line further down its straight when the traced data puts it too close to the
    /// previous corner, so the whole grid fits on the straight behind it (as on the real circuits).
    /// </summary>
    private static List<TrackPoint> PlaceStartLine(List<TrackPoint> line, string id)
    {
        int n = line.Count;
        var headings = TrackGeometry.ComputeHeadings(line);
        var curvature = TrackGeometry.Curvature(headings);
        double sample = 0;
        for (int i = 0; i < n; i++)
        {
            var a = line[i];
            var b = line[(i + 1) % n];
            sample += System.Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        }
        sample /= n;

        const double straight = 0.03;
        int back = 0;
        while (back < n / 2 && curvature[((n - 1 - back) % n + n) % n] <= straight) back++;
        int forward = 0;
        while (forward < n / 2 && curvature[forward] <= straight) forward++;

        // (Suzuka's line is where it really is: the back rows line up in the last, very open, part of the corner.)
        if (id == "suzuka-circuit") return line;
        int needed = (int)System.Math.Ceiling(GridLengthTrackUnits / sample);
        if (back >= needed) return line;
        int shift = System.Math.Max(0, System.Math.Min(forward - 20, needed - back));
        if (shift == 0) return line;
        return line.Skip(shift).Concat(line.Take(shift)).ToList();
    }

    private static double[] SignedCurvature(double[] headings, double sampleLength)
    {
        int n = headings.Length;
        var raw = new double[n];
        for (int i = 0; i < n; i++)
            raw[i] = Simulation.RaceMath.HeadingDelta(headings[((i - 3) % n + n) % n], headings[(i + 3) % n]) / (6 * sampleLength);
        var smooth = new double[n];
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int d = -4; d <= 4; d++) sum += raw[((i + d) % n + n) % n];
            smooth[i] = sum / 9;
        }
        return smooth;
    }

    /// <summary>Scale used to turn the drawn layout into physics for the speed profile (~ Barcelona's real ratio).</summary>
    private const double SpeedMetresPerUnit = 0.77;

    private static TrackDefinition Build(RawTrack raw)
    {
        var rawLine = new List<TrackPoint>(raw.Points.Length / 2);
        for (int i = 0; i < raw.Points.Length; i += 2) rawLine.Add(new TrackPoint(raw.Points[i], raw.Points[i + 1]));

        // Circuits drawn in Blender come as the final line: evenly spaced, starting on the start line, with
        // their own heights. They are used as they are, so the race runs exactly where the scenery was built.
        bool drawn = BlenderLayouts.All.TryGetValue(raw.Id, out var blender);
        if (drawn)
        {
            rawLine = new List<TrackPoint>(blender.Points.Length / 2);
            for (int i = 0; i < blender.Points.Length; i += 2) rawLine.Add(new TrackPoint(blender.Points[i], blender.Points[i + 1]));
        }
        else rawLine = PlaceStartLine(rawLine, raw.Id);
        // The drawn layout is a smoothed version of the traced SVG whose bends are never tighter than the
        // kit's road pieces can follow cleanly. Speeds and braking are computed on that same layout, so
        // cars slow down exactly where the bends you see are.
        // Circuits traced from real GPS data are already clean: no jitter passes, which would also
        // pull narrow hairpins (Mirabeau - Grand Hotel) together.
        bool surveyed = MinRadiusFor.ContainsKey(raw.Id);
        List<TrackPoint> line;
        double width, height;
        if (drawn)
        {
            // Already in place: the bounds keep the scenery margin beyond the furthest point.
            line = rawLine;
            width = line.Max(p => p.X) + TrackGeometry.SceneryMargin;
            height = line.Max(p => p.Y) + TrackGeometry.SceneryMargin;
        }
        else
        {
            var drawable = TrackGeometry.SmoothToMinRadius(rawLine, surveyed ? MinRadiusFor[raw.Id] : MinRadiusTrackUnits,
                allowScale: !surveyed, jitterPasses: surveyed ? 0 : 3);
            (line, width, height) = TrackGeometry.PadTrackBounds(drawable);
        }
        double[] headings = TrackGeometry.ComputeHeadings(line);
        var pitLane = Fixed.TryGetValue(raw.Id, out var fixedParts) ? fixedParts.Pit
            : raw.PitForwardBias is { } bias
            ? TrackGeometry.ComputePitZone(headings, bias)
            : TrackGeometry.ComputePitZone(headings);

        double length = 0;
        double interior = 0;
        double cx = 0, cy = 0;
        foreach (var p in line) { cx += p.X; cy += p.Y; }
        cx /= line.Count;
        cy /= line.Count;
        for (int i = 0; i < line.Count; i++)
        {
            var p = line[i];
            var q = line[(i + 1) % line.Count];
            length += System.Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y));
            // Lateral convention: (-sin h, cos h). Sum which way the infield lies.
            interior += -System.Math.Sin(headings[i]) * (cx - p.X) + System.Math.Cos(headings[i]) * (cy - p.Y);
        }

        // Surveyed circuits are drawn to a known scale, so their bends get their real radius.
        double metresPerUnit = surveyed && RealLapMetres.TryGetValue(raw.Id, out var real) ? real / System.Math.Max(length, 1) : SpeedMetresPerUnit;
        // Speeds are those of the racing line, not of the middle of the road.
        var curvature = SignedCurvature(headings, System.Math.Max(length, 1) / line.Count);
        var racingLine = Simulation.TrafficModel.ComputeRacingLine(curvature, System.Math.Max(length, 1), Simulation.TrafficModel.LineWidth(raw.TrackWidth));
        var profile = TrackGeometry.ComputeSpeedProfile(line, headings, metresPerUnit, racingLine);

        return new TrackDefinition
        {
            Length = System.Math.Max(length, 1),
            Curvature = curvature,
            RacingLine = racingLine,
            // Pits on the outside of the lap, except where the real pit building is in the infield.
            PitSide = InfieldPits.Contains(raw.Id) ? (interior >= 0 ? 1 : -1) : (interior >= 0 ? -1 : 1),
            Elevation = drawn ? blender.Heights : TrackElevation.Build(raw.Id, line.Count),
            Id = raw.Id,
            Name = raw.Name,
            Width = width,
            Height = height,
            TrackWidth = raw.TrackWidth,
            CenterLine = line,
            Headings = headings,
            CornerFactor = profile.Factor,
            SpeedKmh = profile.Kmh,
            PitLane = pitLane,
            EscapeZones = FixedEscapes.TryGetValue(raw.Id, out var escapes) ? escapes.ToList() : TrackGeometry.ComputeEscapeZones(headings, pitLane),
            DrsZones = Fixed.TryGetValue(raw.Id, out var fixedDrs) ? fixedDrs.Drs : TrackGeometry.ComputeDrsZones(profile.Kmh),
            Biome = raw.Biome,
            TimeOfDay = raw.TimeOfDay,
            OvertakingDifficulty = OvertakingDifficulty.TryGetValue(raw.Id, out var difficulty) ? difficulty : 0.5,
            TyreEnergy = TyreEnergy.TryGetValue(raw.Id, out var energy) ? energy : 0,
            RaceLaps = RaceLapsOf(raw.Id),
            Weather = Climate.TryGetValue(raw.Id, out var climate) ? climate : WeatherProfile.Default,
        };
    }
}
