using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// The rulebook as Supabase's tables hold it: one plain column per thing that can be retouched, in Spanish, so they can
/// be edited by hand in its table editor. Reads the rows into a <see cref="Rulebook"/> and writes the ones the game
/// ships with (<see cref="Seed"/>, tools/rules/seed.sql).
/// </summary>
public static class RulebookRows
{
    private static readonly JsonSerializerOptions Snake = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, NumberHandling = JsonNumberHandling.AllowReadingFromString };

    /// <summary>A row of <c>reglamentos</c>.</summary>
    public sealed class Regulation
    {
        public string Id { get; set; } = "";
        public string Nombre { get; set; } = "";
        public string Descripcion { get; set; } = "";
        public double Probabilidad { get; set; } = 1;
        public List<string>? RespondeA { get; set; }
        public int TemporadasMin { get; set; } = 2;
        public int TemporadasMax { get; set; } = 6;
        public double PesoCoche { get; set; } = 0.8;
        // What changes in the race itself (RaceRules).
        public bool Repostaje { get; set; }
        public bool CambioNeumaticos { get; set; } = true;
        public string Energia { get; set; } = "bateria";
        public string AyudaAdelantar { get; set; } = "modo";
        public double VelocidadPunta { get; set; } = 1;
        public double Aceleracion { get; set; } = 1;
        public double Frenada { get; set; } = 1;
        public double CurvasRapidas { get; set; } = 1;
        public double CurvasLentas { get; set; } = 1;
        public double DisenoAero { get; set; } = 1;
        public double DisenoMotor { get; set; } = 1;
        public double DisenoChasis { get; set; } = 1;
        public double CostePiezas { get; set; } = 1;
        public double Fiabilidad { get; set; }
        public double DesgastePiezas { get; set; } = 1;
        public long TopeGasto { get; set; }
        public long DineroDesarrollo { get; set; } = 40_000_000;
        public double SedeTunel { get; set; } = 1;
        public double SedeMotores { get; set; } = 1;
        public double SedeChasis { get; set; } = 1;
        public double SedePilotos { get; set; } = 1;
        public double SedeFabrica { get; set; } = 1;
        public double SedePista { get; set; } = 1;
        public double SedeComercial { get; set; } = 1;
        public double SedeDatos { get; set; } = 1;
    }

    /// <summary>A row of <c>normas</c>: an empty column is something it doesn't touch.</summary>
    public sealed class Norm
    {
        public string Id { get; set; } = "";
        public string Tipo { get; set; } = "";
        public string Nombre { get; set; } = "";
        public string Descripcion { get; set; } = "";
        public double Probabilidad { get; set; } = 1;
        public List<int>? Puntos { get; set; }
        public bool? PuntoPole { get; set; }
        public bool? PuntoVueltaRapida { get; set; }
        public bool? UltimaDoble { get; set; }
        public double? FactorTope { get; set; }
        public double? DiferenciaPremios { get; set; }
        public double? AyudaTunel { get; set; }
        public double? FactorDesarrollo { get; set; }
    }

    /// <summary>A row of <c>reglamento_presion</c>.</summary>
    public sealed class Cause
    {
        public string Id { get; set; } = "";
        public string Nombre { get; set; } = "";
        public string Descripcion { get; set; } = "";
        public double PuntosTemporada { get; set; }
        public double Desde { get; set; }
        public double Hasta { get; set; }
    }

    private static readonly Dictionary<string, HybridKind> Energies = new() { ["bateria"] = HybridKind.Battery, ["kers"] = HybridKind.Kers, ["ninguna"] = HybridKind.None };
    private static readonly Dictionary<string, OvertakeAid> Aids = new() { ["modo"] = OvertakeAid.Boost, ["drs"] = OvertakeAid.Drs, ["ninguna"] = OvertakeAid.None };

    /// <summary>The tables' JSON (as PostgREST gives it) as a rulebook. Rows that make no sense stay out, told in <paramref name="problems"/>.</summary>
    public static Rulebook? Read(string regulations, string norms, string causes, List<string> problems)
    {
        List<TOut> All<TRow, TOut>(string json, string table, Func<TRow, (string Id, string? Wrong)> check, Func<TRow, TOut> made)
        {
            var list = new List<TOut>();
            using var doc = JsonDocument.Parse(json);
            foreach (var row in doc.RootElement.EnumerateArray())
            {
                try
                {
                    var r = row.Deserialize<TRow>(Snake)!;
                    var (id, wrong) = check(r);
                    if (wrong == null) list.Add(made(r)); else problems.Add($"{table} «{id}»: {wrong}");
                }
                catch (JsonException e) { problems.Add($"{table} «{(row.TryGetProperty("id", out var id) ? id.ToString() : "?")}»: {e.Message}"); }
            }
            return list;
        }

        var eras = All<Regulation, Era>(regulations, "reglamentos", r => (r.Id,
            r.Id.Length == 0 || r.Id.Contains('#') ? "id no válido"
            : r.Nombre.Trim().Length == 0 ? "sin nombre"
            : r.PesoCoche is < 0.3 or > 0.97 ? "peso_coche tiene que estar entre 0,3 y 0,97"
            : new[] { r.VelocidadPunta, r.Aceleracion, r.Frenada, r.CurvasRapidas, r.CurvasLentas }.Any(x => x is < 0.2 or > 3) ? "lo que premian los circuitos va de 0,2 a 3"
            : new[] { r.DisenoAero, r.DisenoMotor, r.DisenoChasis }.Any(x => x is < 0 or > 3) ? "los diseños van de 0 a 3"
            : new[] { r.SedeTunel, r.SedeMotores, r.SedeChasis, r.SedePilotos, r.SedeFabrica, r.SedePista, r.SedeComercial, r.SedeDatos }.Any(x => x is < 0 or > 3) ? "la sede va de 0 a 3"
            : r.CostePiezas is < 0.2 or > 4 || r.DesgastePiezas is < 0 or > 4 ? "coste_piezas o desgaste_piezas fuera de rango"
            : r.Fiabilidad is < -0.3 or > 0.15 ? "fiabilidad va de -0,3 a 0,15"
            : r.TopeGasto < 0 || r.DineroDesarrollo < 0 ? "dinero negativo"
            : !Energies.ContainsKey(r.Energia) ? $"energia tiene que ser {string.Join(", ", Energies.Keys)}"
            : !Aids.ContainsKey(r.AyudaAdelantar) ? $"ayuda_adelantar tiene que ser {string.Join(", ", Aids.Keys)}"
            : r.TemporadasMin < 1 || r.TemporadasMax < Math.Max(2, r.TemporadasMin) ? "temporadas_max tiene que ser 2 o más, y no menos que temporadas_min"
            : null),
            r => new Era(r.Id, r.Nombre.Trim(), r.Descripcion.Trim(), r.PesoCoche,
                new Dictionary<CarStat, double>
                {
                    [CarStat.TopSpeed] = r.VelocidadPunta, [CarStat.Acceleration] = r.Aceleracion, [CarStat.Braking] = r.Frenada,
                    [CarStat.HighSpeedCorners] = r.CurvasRapidas, [CarStat.LowSpeedCorners] = r.CurvasLentas,
                },
                new Dictionary<string, double> { ["AERO"] = r.DisenoAero, ["POWERTRAIN"] = r.DisenoMotor, ["CHASSIS"] = r.DisenoChasis },
                r.CostePiezas, r.Fiabilidad, r.DesgastePiezas, r.TopeGasto, r.DineroDesarrollo,
                new Dictionary<Facility, double>
                {
                    [Facility.WindTunnel] = r.SedeTunel, [Facility.EngineCentre] = r.SedeMotores, [Facility.ChassisWorkshop] = r.SedeChasis, [Facility.Simulator] = r.SedePilotos,
                    [Facility.Factory] = r.SedeFabrica, [Facility.TestTrack] = r.SedePista, [Facility.Offices] = r.SedeComercial, [Facility.DataCentre] = r.SedeDatos,
                })
            { Answers = r.RespondeA ?? new(), Chance = Math.Max(0, r.Probabilidad), MinSeasons = r.TemporadasMin, MaxSeasons = r.TemporadasMax,
                Race = new() { Refuelling = r.Repostaje, TyreChanges = r.CambioNeumaticos, Hybrid = Energies[r.Energia], Overtake = Aids[r.AyudaAdelantar] } });

        string[] kinds = { SportingNorm.Points, SportingNorm.Money, SportingNorm.Development, SportingNorm.Calendar };
        var rules = All<Norm, SportingNorm>(norms, "normas", n => (n.Id,
            n.Id.Length == 0 || n.Nombre.Trim().Length == 0 ? "sin id o sin nombre"
            : !kinds.Contains(n.Tipo) ? $"tipo tiene que ser {string.Join(", ", kinds)}"
            : n.Puntos is { } p && (p.Count is 0 or > 22 || p[0] <= 0 || p.Any(x => x < 0) || p.Zip(p.Skip(1)).Any(x => x.Second > x.First)) ? "puntos va de más a menos, de 1 a 22 puestos"
            : n.FactorTope is <= 0 or > 5 || n.FactorDesarrollo is < 0 or > 5 ? "factor fuera de rango (0 a 5)"
            : n.DiferenciaPremios is < 0 or > 1.9 ? "diferencia_premios va de 0 a 1,9"
            : n.AyudaTunel is < 0 or > 3 ? "ayuda_tunel va de 0 a 3"
            : null),
            n => new SportingNorm
            {
                Id = n.Id, Kind = n.Tipo, Name = n.Nombre.Trim(), Description = n.Descripcion.Trim(), Chance = Math.Max(0, n.Probabilidad),
                PointsTable = n.Puntos, PolePoint = n.PuntoPole, FastestLapPoint = n.PuntoVueltaRapida, DoubleFinale = n.UltimaDoble,
                CapFactor = n.FactorTope, PrizeSpread = n.DiferenciaPremios, TunnelScale = n.AyudaTunel, DevelopmentFactor = n.FactorDesarrollo,
            });

        var known = PressureCause.Default.Select(c => c.Id).ToHashSet();
        var pressure = All<Cause, PressureCause>(causes, "reglamento_presion", c => (c.Id,
            !known.Contains(c.Id) ? $"las causas son {string.Join(", ", known)}" : c.PuntosTemporada < 0 ? "puntos_temporada negativo" : c.Desde == c.Hasta ? "desde y hasta no pueden ser iguales" : null),
            c => new PressureCause(c.Id, c.Nombre.Trim(), c.Descripcion.Trim(), c.PuntosTemporada, c.Desde, c.Hasta));

        // Without two regulations there is nothing to change to: better keep what there was.
        if (eras.Count < 2) { problems.Add("reglamentos: hacen falta al menos dos activos"); return null; }
        return new Rulebook(eras, rules, pressure);
    }

    /// <summary>The game's own rulebook as SQL for those tables.</summary>
    public static string Seed()
    {
        var sql = new StringBuilder();
        string T(string s) => $"'{s.Replace("'", "''")}'";
        string N(double x) => x.ToString("0.####", CultureInfo.InvariantCulture);
        string B(bool? b) => b switch { true => "true", false => "false", _ => "null" };
        string D(double? x) => x is { } v ? N(v) : "null";
        void Table(string name, string columns, IEnumerable<string> rows) =>
            sql.Append($"insert into public.{name} ({columns}) values\n  ").Append(string.Join(",\n  ", rows.Select((r, i) => $"({r}, {(i + 1) * 10})"))).Append("\non conflict (id) do nothing;\n\n");

        Table("reglamentos", "id, nombre, descripcion, probabilidad, responde_a, temporadas_min, temporadas_max, repostaje, cambio_neumaticos, energia, ayuda_adelantar, peso_coche, velocidad_punta, aceleracion, frenada, curvas_rapidas, curvas_lentas, "
            + "diseno_aero, diseno_motor, diseno_chasis, coste_piezas, fiabilidad, desgaste_piezas, tope_gasto, dinero_desarrollo, "
            + "sede_tunel, sede_motores, sede_chasis, sede_pilotos, sede_fabrica, sede_pista, sede_comercial, sede_datos, orden",
            Eras.All.Select(e => string.Join(", ", new[] { T(e.Id), T(e.Name), T(e.Description), N(e.Chance), $"array[{string.Join(", ", e.Answers.Select(T))}]::text[]", N(e.MinSeasons), N(e.MaxSeasons),
                    B(e.Race.Refuelling), B(e.Race.TyreChanges), T(Energies.First(x => x.Value == e.Race.Hybrid).Key), T(Aids.First(x => x.Value == e.Race.Overtake).Key), N(e.CarShare) }
                .Concat(new[] { CarStat.TopSpeed, CarStat.Acceleration, CarStat.Braking, CarStat.HighSpeedCorners, CarStat.LowSpeedCorners }.Select(s => N(e.Weight(s))))
                .Concat(new[] { "AERO", "POWERTRAIN", "CHASSIS" }.Select(d => N(e.Gain(d))))
                .Concat(new[] { N(e.CostFactor), N(e.ReliabilityShift), N(e.WearFactor), e.BudgetCap.ToString(), e.SeasonAllowance.ToString() })
                .Concat(new[] { Facility.WindTunnel, Facility.EngineCentre, Facility.ChassisWorkshop, Facility.Simulator, Facility.Factory, Facility.TestTrack, Facility.Offices, Facility.DataCentre }.Select(f => N(e.Impact(f)))))));
        Table("normas", "id, tipo, nombre, descripcion, probabilidad, puntos, punto_pole, punto_vuelta_rapida, ultima_doble, factor_tope, diferencia_premios, ayuda_tunel, factor_desarrollo, orden",
            SportingNorm.Default.Select(n => string.Join(", ", T(n.Id), T(n.Kind), T(n.Name), T(n.Description), N(n.Chance),
                n.PointsTable is { } p ? $"array[{string.Join(", ", p)}]" : "null", B(n.PolePoint), B(n.FastestLapPoint), B(n.DoubleFinale), D(n.CapFactor), D(n.PrizeSpread), D(n.TunnelScale), D(n.DevelopmentFactor))));
        Table("reglamento_presion", "id, nombre, descripcion, puntos_temporada, desde, hasta, orden",
            PressureCause.Default.Select(c => string.Join(", ", T(c.Id), T(c.Name), T(c.Description), N(c.PerSeason), N(c.From), N(c.To))));
        return sql.ToString().TrimEnd() + "\n";
    }
}
