"""The team messages (MM4-style events) the game ships with. Run to regenerate
src/Online/EventTemplates.Default.cs (the copy built into the game and the server) and
tools/events/seed.sql (the same rows for Supabase's public.team_event_templates)."""
import json, pathlib

def form(target, stat, amount): return {"type": "form", "target": target, "stat": stat, "amount": amount}
def money(amount): return {"type": "money", "amount": amount}
def repair(): return {"type": "repair"}
def design(days): return {"type": "design", "amount": days}
def opt(id, label, reply, effects, default=False): return {"id": id, "label": label, "reply": reply, "default": default, "effects": effects}

T = [
  # ---------- Before the Grand Prix ----------
  dict(id="pre_strategy_priority", kind="pre", sender="driver", trigger="behind_teammate", weight=1.2, cooldown=3,
       subject="«Quiero prioridad en la estrategia»",
       body="«Jefe, en {track} {teammate} siempre elige primero cuándo parar. Esta vez quiero que la estrategia se piense para mí.»",
       options=[
         opt("give", "Dársela a {driver}", "«Gracias. No te vas a arrepentir.»", [form("driver", "pace", 2), form("teammate", "consistency", -2)]),
         opt("equal", "Igualdad: cada uno su estrategia", "«Vale… aunque esperaba más.»", [form("driver", "consistency", 1)]),
         opt("no", "«Aquí decido yo»", "«Entendido. Ya veremos en la pista.»", [form("driver", "pace", -2)], default=True),
       ]),
  dict(id="pre_worn_part", kind="pre", sender="chief", trigger="worn_part", weight=1.6, cooldown=1,
       subject="{part} al {condition} %",
       body="«El {part} del coche de {driver} está muy gastado. Si corre así en {track} puede romperse. Podemos repararlo antes de la carrera.»",
       options=[
         opt("repair", "Repararlo", "«Hecho. Saldrá como nuevo.»", [repair()]),
         opt("risk", "Correr así", "«Tú mandas. Cruzaremos los dedos.»", [], default=True),
       ]),
  dict(id="pre_sponsor_event", kind="pre", sender="sponsor", trigger="has_sponsor", weight=0.9, cooldown=4,
       subject="Acto promocional antes de la carrera",
       body="«Nos encantaría tener a {driver} en un acto con clientes la mañana del GP de {track}. Pagamos bien por la hora.»",
       options=[
         opt("accept", "Aceptar con {driver}", "«¡Perfecto! Gracias por la colaboración.»", [money(300000), form("driver", "consistency", -1)]),
         opt("teammate", "Mandar a {teammate}", "«También nos vale. ¡Gracias!»", [money(300000), form("teammate", "consistency", -1)]),
         opt("decline", "Rechazarlo", "«Lo entendemos. Otra vez será.»", [], default=True),
       ]),
  dict(id="pre_simulator", kind="pre", sender="engineer", trigger="always", weight=0.7, cooldown=3,
       subject="Sesión extra de simulador para {driver}",
       body="«{driver} no termina de encontrar la referencia de frenada en {track}. Con una sesión más de simulador lo tendríamos.»",
       options=[
         opt("pay", "Pagar la sesión (250 k $)", "«Reservada. Mañana a primera hora.»", [money(-250000), form("driver", "braking", 2), form("driver", "pace", 1)]),
         opt("no", "No hace falta", "«Como veas.»", [], default=True),
       ]),
  dict(id="pre_pressure", kind="pre", sender="driver", trigger="no_points_streak", weight=1.1, cooldown=3,
       subject="«Siento la presión»",
       body="«Llevamos varias carreras sin puntos y se nota en el box. Necesito saber qué esperas de mí en {track}.»",
       options=[
         opt("calm", "Calmarle: «Disfruta y suma»", "«Gracias, me quito un peso de encima.»", [form("driver", "consistency", 2)]),
         opt("push", "Exigirle: «Quiero puntos ya»", "«Vale. Voy a por todas.»", [form("driver", "pace", 2), form("driver", "consistency", -2)]),
         opt("nothing", "No decir nada", "«…»", [form("driver", "consistency", -1)], default=True),
       ]),
  dict(id="pre_pit_practice", kind="pre", sender="crew", trigger="always", weight=0.6, cooldown=4,
       subject="Ensayo de salidas y paradas",
       body="«Los chicos quieren echar horas extra ensayando con los pilotos antes de {track}. Cuesta algo, pero se nota en la salida.»",
       options=[
         opt("pay", "Pagar las horas extra (150 k $)", "«¡Gracias, jefe! Estaremos finos.»", [money(-150000), form("both", "starts", 2)]),
         opt("no", "No, ya estamos bien", "«Vale.»", [], default=True),
       ]),
  # ---------- After the Grand Prix ----------
  dict(id="post_retired", kind="post", sender="driver", trigger="retired", weight=1.8, cooldown=0,
       subject="«Así no se puede ganar nada»",
       body="«Abandonar en {track} me ha dolido mucho. Quiero saber qué vais a hacer para que no vuelva a pasar.»",
       options=[
         opt("sorry", "Disculparte en nombre del equipo", "«Al menos lo reconocéis.»", [form("driver", "consistency", 1)]),
         opt("factory", "Llevarle a la fábrica con los ingenieros (200 k $)", "«Eso me gusta. Quiero estar encima del coche.»", [money(-200000), form("driver", "pace", 1), form("driver", "consistency", 1)]),
         opt("defend", "Defender al equipo: «Fue mala suerte»", "«Mala suerte… ya.»", [form("driver", "consistency", -2)], default=True),
       ]),
  dict(id="post_podium", kind="post", sender="driver", trigger="podium", weight=1.5, cooldown=2,
       subject="«¡Qué carrera!»",
       body="«¡{position}.º en {track}! El coche iba de lujo. ¿Lo celebramos con el equipo?»",
       options=[
         opt("party", "Celebración con todo el equipo (300 k $)", "«¡Así da gusto!»", [money(-300000), form("driver", "pace", 1), form("teammate", "consistency", 1)]),
         opt("congrats", "Felicitarle", "«¡Gracias, jefe!»", [form("driver", "consistency", 1)], default=True),
         opt("more", "«Bien, pero quiero más»", "«Entendido, a por la siguiente.»", [form("driver", "pace", 1), form("driver", "consistency", -1)]),
       ]),
  dict(id="post_teammates", kind="post", sender="engineer", trigger="teammates_close", weight=1.2, cooldown=3,
       subject="Se han jugado el puesto entre ellos",
       body="«{driver} y {teammate} han estado peleando rueda con rueda en {track}. Nos ha costado tiempo a los dos. ¿Cómo lo gestionamos?»",
       options=[
         opt("favor", "Favorecer a {driver}", "«Se lo diré a los dos.»", [form("driver", "racecraft", 2), form("teammate", "consistency", -2)]),
         opt("free", "Que corran libres", "«Habrá chispas, pero vale.»", [form("both", "racecraft", 1), form("both", "consistency", -1)], default=True),
         opt("calm", "Calmar a los dos", "«Buena idea. Hablaré con ellos.»", [form("both", "consistency", 1), form("both", "racecraft", -1)]),
       ]),
  dict(id="post_bad_race", kind="post", sender="engineer", trigger="no_points", weight=1.0, cooldown=2,
       subject="Análisis de datos tras {track}",
       body="«Ninguno de los dos ha puntuado. Los datos dicen dónde perdemos más; podemos centrar la semana en una cosa.»",
       options=[
         opt("braking", "Trabajar la frenada (200 k $)", "«Nos ponemos con ello.»", [money(-200000), form("both", "braking", 1)]),
         opt("tyres", "Trabajar los neumáticos (200 k $)", "«Nos ponemos con ello.»", [money(-200000), form("both", "tyreManagement", 1)]),
         opt("nothing", "Seguir como estamos", "«De acuerdo.»", [], default=True),
       ]),
]

T += [
  # ---------- After the Grand Prix, from the engineers' report ----------
  dict(id="post_weak_stat", kind="post", sender="chief", trigger="weak_stat", weight=1.4, cooldown=3,
       subject="Perdemos en {stat}",
       body="«Los datos de {track} son claros: en {stat} estamos por detrás de la parrilla, y es justo lo que más contaba. Podemos meter horas extra en la fábrica para que los diseños lleguen antes.»",
       options=[
         opt("rush", "Horas extra en la fábrica (400 k $)", "«Nos ponemos ya. Los diseños llegarán antes.»", [money(-400000), design(2)]),
         opt("drivers", "Que los pilotos lo compensen en el simulador (200 k $)", "«Les prepararemos un programa específico.»", [money(-200000), form("both", "pace", 1)]),
         opt("plan", "Seguir con el plan de desarrollo", "«De acuerdo. Seguimos como estaba previsto.»", [], default=True),
       ]),
  dict(id="post_beaten_quali", kind="post", sender="driver", trigger="beaten_quali", weight=1.3, cooldown=3,
       subject="«Quiero ver los datos de {teammate}»",
       body="«Salir {position}.º en {track} mientras {teammate} va tan por delante no es normal. Quiero ver su telemetría y su reglaje de clasificación.»",
       options=[
         opt("share", "Compartirle los datos de {teammate}", "«Gracias. Ya veo dónde pierdo.»", [form("driver", "pace", 2), form("teammate", "consistency", -1)]),
         opt("sim", "Sesión de clasificación en el simulador (150 k $)", "«Perfecto, la vuelta a una vuelta es lo que me falta.»", [money(-150000), form("driver", "pace", 1), form("driver", "consistency", 1)]),
         opt("no", "«Cada uno trabaja lo suyo»", "«Vale. Lo sacaré yo solo.»", [form("driver", "consistency", -1)], default=True),
       ]),
  dict(id="post_mistakes", kind="post", sender="engineer", trigger="many_mistakes", weight=1.2, cooldown=2,
       subject="{position} errores de {driver} en {track}",
       body="«{driver} se ha salido de la trazada demasiadas veces ({position} errores). Nos ha costado tiempo y neumáticos. ¿Cómo lo enfocamos?»",
       options=[
         opt("coach", "Trabajo con el preparador mental (150 k $)", "«Le vendrá bien. Lo organizo.»", [money(-150000), form("driver", "consistency", 2)]),
         opt("talk", "Hablar con él: «Menos riesgos»", "«Se lo transmito. Irá más conservador.»", [form("driver", "consistency", 1), form("driver", "pace", -1)]),
         opt("nothing", "Dejarlo pasar", "«Como veas.»", [], default=True),
       ]),
  dict(id="post_comeback", kind="post", sender="driver", trigger="comeback", weight=1.2, cooldown=3,
       subject="«¿Has visto esa remontada?»",
       body="«¡{position} puestos ganados en {track}! Cada adelantamiento ha salido como lo planeamos. Así quiero correr siempre.»",
       options=[
         opt("praise", "Felicitarle delante del equipo", "«¡Gracias, jefe! Eso motiva.»", [form("driver", "racecraft", 1), form("driver", "consistency", 1)], default=True),
         opt("quali", "«Ahora toca clasificar mejor»", "«Tienes razón. Si salgo delante, mejor.»", [form("driver", "pace", 1)]),
       ]),
  dict(id="post_pace_wasted", kind="post", sender="engineer", trigger="pace_wasted", weight=1.1, cooldown=3,
       subject="El ritmo daba para más en {track}",
       body="«Fuimos {position}.º en vuelta rápida entre los equipos, pero el resultado no lo refleja. Entre la estrategia, el tráfico y la clasificación nos dejamos puntos.»",
       options=[
         opt("review", "Revisar la estrategia con todo el equipo (100 k $)", "«Buena idea. Saldremos con un plan más claro.»", [money(-100000), form("both", "consistency", 1)]),
         opt("starts", "Ensayar salidas para ganar puestos al principio (150 k $)", "«Los chicos y los pilotos se ponen con ello.»", [money(-150000), form("both", "starts", 2)]),
         opt("nothing", "«Ya llegarán los resultados»", "«Ojalá. El coche está ahí.»", [], default=True),
       ]),
]

root = pathlib.Path(__file__).resolve().parents[2]
for t in T:
    assert sum(o["default"] for o in t["options"]) == 1, t["id"]
data = json.dumps(T, ensure_ascii=False, indent=1)
cs = ('// Generated by tools/events/templates.py — edit that file (or the rows in Supabase), not this one.\n'
      'namespace DemoRacing.Online;\n\n'
      'public static partial class EventTemplates\n{\n'
      '    /// <summary>The messages the game ships with (the same rows as Supabase\'s team_event_templates).</summary>\n'
      '    public const string DefaultJson = """\n' + data + '\n""";\n}\n')
(root / "src/Online/EventTemplates.Default.cs").write_text(cs, encoding="utf-8")

def q(s): return "'" + s.replace("'", "''") + "'"
rows = ",\n".join(f"({q(t['id'])},{q(t['kind'])},{q(t['sender'])},{q(t['trigger'])},{t['weight']},{t['cooldown']},{q(t['subject'])},{q(t['body'])},{q(json.dumps(t['options'], ensure_ascii=False))}::jsonb,true)" for t in T)
sql = ("insert into public.team_event_templates (id, kind, sender, trigger, weight, cooldown, subject, body, options, enabled) values\n"
       + rows + "\non conflict (id) do nothing;\n")
(root / "tools/events/seed.sql").write_text(sql, encoding="utf-8")
print(len(T), "templates")
