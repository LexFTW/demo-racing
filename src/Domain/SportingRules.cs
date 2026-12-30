using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace DemoRacing.Domain;

/// <summary>
/// A league's sporting rules: what a season's vote can change without touching the cars (the points, the money, the
/// wind tunnel's sliding scale). They stay as voted until another vote changes them, whatever the regulation.
/// </summary>
public sealed record SportingRules
{
    /// <summary>Points by finishing position, the winner first.</summary>
    public IReadOnlyList<int> Points { get; init; } = ChampionshipPoints.Table;
    /// <summary>A point for the pole, and one for the fastest lap (if that car finishes in the points).</summary>
    public bool PolePoint { get; init; }
    public bool FastestLapPoint { get; init; }
    /// <summary>The last Grand Prix of the season scores double.</summary>
    public bool DoubleFinale { get; init; }
    /// <summary>On the regulation's budget cap (1 = as it is).</summary>
    public double CapFactor { get; init; } = 1;
    /// <summary>How far apart the constructors' prizes are (1 = 30 M to 10 M, 0 = the same for all).</summary>
    public double PrizeSpread { get; init; } = 1;
    /// <summary>How much the wind tunnel's sliding scale helps the last over the first (0 = the same hours for all).</summary>
    public double TunnelScale { get; init; } = 1;
    /// <summary>On the development money each team gets at the start of a season.</summary>
    public double DevelopmentFactor { get; init; } = 1;

    public int For(int position, bool retired) => retired || position < 1 || position > Points.Count ? 0 : Points[position - 1];

    /// <summary>The budget cap with this regulation (0 = none).</summary>
    public long Cap(Era era) => era.BudgetCap <= 0 ? 0 : Round(era.BudgetCap * CapFactor);
    public long Allowance(Era era) => Round(era.SeasonAllowance * DevelopmentFactor);
    /// <summary>The constructors' prize: always 20 M on average, 2 M a place around it, as far apart as the rules say.</summary>
    public long Prize(int position) => Math.Max(1_000_000, Round(20_000_000 + (6 - Math.Clamp(position, 1, 11)) * 2_000_000 * PrizeSpread));
    /// <summary>The tunnel's hours with the sliding scale stretched or flattened around its middle.</summary>
    public double TunnelGrant(int place, int teams) => CarDevelopment.TunnelBase * (1 + TunnelScale * (CarDevelopment.TunnelGrant(place, teams) / CarDevelopment.TunnelBase - 1));

    private static long Round(double money) => (long)Math.Round(money / 100_000) * 100_000;

    /// <summary>
    /// A race's points per car (<paramref name="finale"/>: the season's last round). The extra points go to the car
    /// that started first and, among those that score by their place, to the fastest lap.
    /// </summary>
    public int[] Score(IReadOnlyList<(int Position, bool Retired, int Grid, long BestLapMs)> cars, bool finale)
    {
        int times = finale && DoubleFinale ? 2 : 1;
        var points = cars.Select(c => For(c.Position, c.Retired) * times).ToArray();
        if (FastestLapPoint)
        {
            int best = -1;
            for (int i = 0; i < cars.Count; i++)
                if (cars[i].BestLapMs > 0 && (best < 0 || cars[i].BestLapMs < cars[best].BestLapMs)) best = i;
            if (best >= 0 && For(cars[best].Position, cars[best].Retired) > 0) points[best] += times;
        }
        if (PolePoint)
            for (int i = 0; i < cars.Count; i++) if (cars[i].Grid == 1) points[i] += times;
        return points;
    }

    public bool SameAs(SportingRules o) => Points.SequenceEqual(o.Points) && this with { Points = o.Points } == o;
}

/// <summary>
/// A sporting rule that can come up for the vote at the end of a season. It only says what it changes; the rest of the
/// league's rules stay. The server's come from Supabase's <c>normas</c>.
/// </summary>
public sealed record SportingNorm
{
    public const string Points = "puntos", Money = "dinero", Development = "desarrollo", Calendar = "calendario";

    public string Id { get; init; } = "";
    /// <summary>What it is about: one of the constants above. A calendar one swaps a circuit instead of changing a rule.</summary>
    public string Kind { get; init; } = Points;
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>How often it comes up (1 = normal, 0 = never).</summary>
    public double Chance { get; init; } = 1;

    public IReadOnlyList<int>? PointsTable { get; init; }
    public bool? PolePoint { get; init; }
    public bool? FastestLapPoint { get; init; }
    public bool? DoubleFinale { get; init; }
    public double? CapFactor { get; init; }
    public double? PrizeSpread { get; init; }
    public double? TunnelScale { get; init; }
    public double? DevelopmentFactor { get; init; }

    /// <summary>A calendar swap's circuits, once proposed to a league.</summary>
    public string? CircuitOut { get; init; }
    public string? CircuitIn { get; init; }

    [JsonIgnore] public bool IsSwap => Kind == Calendar;

    public SportingRules Apply(SportingRules r) => r with
    {
        Points = PointsTable is { Count: > 0 } ? PointsTable : r.Points,
        PolePoint = PolePoint ?? r.PolePoint,
        FastestLapPoint = FastestLapPoint ?? r.FastestLapPoint,
        DoubleFinale = DoubleFinale ?? r.DoubleFinale,
        CapFactor = CapFactor ?? r.CapFactor,
        PrizeSpread = PrizeSpread ?? r.PrizeSpread,
        TunnelScale = TunnelScale ?? r.TunnelScale,
        DevelopmentFactor = DevelopmentFactor ?? r.DevelopmentFactor,
    };

    /// <summary>Whether voting it would change anything in a league (a cap needs a regulation with one; a swap, a circuit out of the calendar).</summary>
    public bool Fits(SportingRules rules, Era era, IReadOnlyCollection<string> outside) =>
        IsSwap ? outside.Count > 0 : !Apply(rules).SameAs(rules) && (CapFactor == null || era.BudgetCap > 0 || !(this with { CapFactor = null }).Apply(rules).SameAs(rules));

    /// <summary>
    /// The season's only proposal, drawn among the ones that would change something (null = none would). The likelier
    /// ones come up more; one already voted down or in last season waits its turn.
    /// </summary>
    public static SportingNorm? Draw(IEnumerable<SportingNorm> library, SportingRules rules, Era era, IReadOnlyList<string> calendar,
        IReadOnlyList<string> circuits, IReadOnlyCollection<string> recent, string seed, Func<string, double> roll)
    {
        var outside = circuits.Where(c => !calendar.Contains(c)).ToList();
        var fit = library.Where(n => n.Chance > 0 && n.Fits(rules, era, outside)).ToList();
        if (fit.Where(n => !recent.Contains(n.Id)).ToList() is { Count: > 0 } fresh) fit = fresh;
        var norm = fit.OrderBy(n => -Math.Log(Math.Max(1e-9, roll(seed + n.Id))) / n.Chance).ThenBy(n => n.Id, StringComparer.Ordinal).FirstOrDefault();
        return norm is not { IsSwap: true } ? norm : norm with
        {
            CircuitOut = calendar.OrderBy(c => roll(seed + "out" + c)).First(),
            CircuitIn = outside.OrderBy(c => roll(seed + "in" + c)).First(),
        };
    }

    /// <summary>The norms the game ships with (the same rows as Supabase's <c>normas</c>).</summary>
    public static readonly IReadOnlyList<SportingNorm> Default = new SportingNorm[]
    {
        new() { Id = "puntos-actuales", Name = "Puntos actuales", Description = "25 puntos al ganador y puntúan los diez primeros.", PointsTable = ChampionshipPoints.Table },
        new() { Id = "puntos-90", Name = "Puntos de los 90", Description = "Solo puntúan los seis primeros: 10, 6, 4, 3, 2 y 1.", PointsTable = new[] { 10, 6, 4, 3, 2, 1 } },
        new() { Id = "puntos-2003", Name = "Puntos de 2003", Description = "Puntúan los ocho primeros y ganar vale poco más que ser segundo: 10, 8, 6, 5, 4, 3, 2 y 1.", PointsTable = new[] { 10, 8, 6, 5, 4, 3, 2, 1 } },
        new() { Id = "puntos-quince", Name = "Puntos hasta el 15.º", Description = "Puntúan quince coches: los equipos de atrás dejan de irse a casa con las manos vacías.", PointsTable = new[] { 30, 24, 20, 17, 15, 13, 11, 9, 7, 6, 5, 4, 3, 2, 1 } },
        new() { Id = "punto-pole", Name = "Un punto por la pole", Description = "El que salga primero se lleva un punto extra.", PolePoint = true },
        new() { Id = "sin-punto-pole", Name = "Quitar el punto de la pole", Description = "Salir primero deja de dar puntos.", PolePoint = false },
        new() { Id = "punto-vuelta-rapida", Name = "Un punto por la vuelta rápida", Description = "Un punto extra para la vuelta más rápida, si acaba en los puntos.", FastestLapPoint = true },
        new() { Id = "sin-punto-vuelta-rapida", Name = "Quitar el punto de la vuelta rápida", Description = "La vuelta más rápida deja de dar puntos.", FastestLapPoint = false },
        new() { Id = "ultima-doble", Name = "Última carrera con puntos dobles", Description = "El último Gran Premio reparte el doble de puntos.", DoubleFinale = true },
        new() { Id = "ultima-normal", Name = "Quitar los puntos dobles", Description = "La última carrera vuelve a valer lo mismo que las demás.", DoubleFinale = false },
        new() { Id = "tope-bajo", Kind = Money, Name = "Bajar el tope de gasto", Description = "Un 25 % menos para diseños, reparaciones y coche nuevo.", CapFactor = 0.75 },
        new() { Id = "tope-alto", Kind = Money, Name = "Subir el tope de gasto", Description = "Un 30 % más para diseños, reparaciones y coche nuevo.", CapFactor = 1.3 },
        new() { Id = "tope-normal", Kind = Money, Name = "Volver al tope de gasto del reglamento", Description = "El tope vuelve a ser el que marca el reglamento.", CapFactor = 1, Chance = 0.6 },
        new() { Id = "premios-repartidos", Kind = Money, Name = "Premios más repartidos", Description = "El campeón de constructores cobra 24 M y el último, 16 M.", PrizeSpread = 0.4 },
        new() { Id = "premios-campeon", Kind = Money, Name = "Premios para los mejores", Description = "El campeón de constructores cobra 35 M y el último, 5 M.", PrizeSpread = 1.5 },
        new() { Id = "premios-normales", Kind = Money, Name = "Volver a los premios de siempre", Description = "El campeón de constructores cobra 30 M y el último, 10 M.", PrizeSpread = 1, Chance = 0.6 },
        new() { Id = "tunel-ultimos", Kind = Development, Name = "Más túnel para los últimos", Description = "Los líderes pierden horas de túnel de viento y los de atrás las ganan.", TunnelScale = 1.7 },
        new() { Id = "tunel-igual", Kind = Development, Name = "El mismo túnel para todos", Description = "Todos los equipos reciben las mismas horas de túnel de viento.", TunnelScale = 0 },
        new() { Id = "tunel-normal", Kind = Development, Name = "Volver al reparto de túnel de siempre", Description = "Los líderes, algo menos de túnel; los últimos, algo más.", TunnelScale = 1, Chance = 0.6 },
        new() { Id = "desarrollo-mas", Kind = Development, Name = "Más dinero de desarrollo", Description = "Cada equipo empieza la temporada con un 25 % más para diseñar piezas.", DevelopmentFactor = 1.25 },
        new() { Id = "desarrollo-menos", Kind = Development, Name = "Menos dinero de desarrollo", Description = "Cada equipo empieza la temporada con un 25 % menos para diseñar piezas.", DevelopmentFactor = 0.75 },
        new() { Id = "desarrollo-normal", Kind = Development, Name = "Volver al dinero de desarrollo de siempre", Description = "La cantidad que marca el reglamento.", DevelopmentFactor = 1, Chance = 0.6 },
        new() { Id = "cambio-circuito", Kind = Calendar, Name = "Cambiar un circuito", Description = "Un Gran Premio deja el calendario y entra otro en su lugar.", Chance = 2.5 },
    };
}
