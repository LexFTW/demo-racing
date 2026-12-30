-- Las normas del juego, para retocar a mano en el editor de tablas de Supabase. El servidor lee las filas activas cada 5 minutos.
-- Las ligas guardan una copia del reglamento que usan: un retoque solo se nota en la próxima votación.

create table public.reglamentos (
  id text primary key check (id ~ '^[a-z0-9-]+$'),
  nombre text not null,
  descripcion text not null default '',
  activo boolean not null default true,
  probabilidad numeric not null default 1 check (probabilidad >= 0),
  responde_a text[] not null default '{}' check (responde_a <@ array['dominio','aburrimiento','dinero','seguridad','desgaste']),
  temporadas_min int not null default 2 check (temporadas_min >= 1),
  temporadas_max int not null default 6 check (temporadas_max >= 2 and temporadas_max >= temporadas_min),
  repostaje boolean not null default false,
  cambio_neumaticos boolean not null default true,
  energia text not null default 'bateria' check (energia in ('bateria', 'kers', 'ninguna')),
  ayuda_adelantar text not null default 'modo' check (ayuda_adelantar in ('modo', 'drs', 'ninguna')),
  peso_coche numeric not null default 0.8 check (peso_coche between 0.3 and 0.97),
  velocidad_punta numeric not null default 1 check (velocidad_punta between 0.2 and 3),
  aceleracion numeric not null default 1 check (aceleracion between 0.2 and 3),
  frenada numeric not null default 1 check (frenada between 0.2 and 3),
  curvas_rapidas numeric not null default 1 check (curvas_rapidas between 0.2 and 3),
  curvas_lentas numeric not null default 1 check (curvas_lentas between 0.2 and 3),
  diseno_aero numeric not null default 1 check (diseno_aero between 0 and 3),
  diseno_motor numeric not null default 1 check (diseno_motor between 0 and 3),
  diseno_chasis numeric not null default 1 check (diseno_chasis between 0 and 3),
  coste_piezas numeric not null default 1 check (coste_piezas between 0.2 and 4),
  fiabilidad numeric not null default 0 check (fiabilidad between -0.3 and 0.15),
  desgaste_piezas numeric not null default 1 check (desgaste_piezas between 0 and 4),
  tope_gasto bigint not null default 0 check (tope_gasto >= 0),
  dinero_desarrollo bigint not null default 40000000 check (dinero_desarrollo >= 0),
  sede_tunel numeric not null default 1 check (sede_tunel between 0 and 3),
  sede_motores numeric not null default 1 check (sede_motores between 0 and 3),
  sede_chasis numeric not null default 1 check (sede_chasis between 0 and 3),
  sede_pilotos numeric not null default 1 check (sede_pilotos between 0 and 3),
  sede_fabrica numeric not null default 1 check (sede_fabrica between 0 and 3),
  sede_pista numeric not null default 1 check (sede_pista between 0 and 3),
  sede_comercial numeric not null default 1 check (sede_comercial between 0 and 3),
  sede_datos numeric not null default 1 check (sede_datos between 0 and 3),
  orden int not null default 1000,
  notas text
);
comment on table public.reglamentos is 'Reglamentos técnicos que la FIA puede proponer. Una liga guarda su copia al adoptarlo: retocar aquí solo afecta a las próximas votaciones (y reg-2026, a las ligas nuevas). Para quitar uno, activo = false.';
comment on column public.reglamentos.probabilidad is '1 = normal, 2 = sale el doble, 0 = nunca';
comment on column public.reglamentos.responde_a is 'Causas de reglamento_presion a las que da respuesta: sale tres veces más cuando una de ellas ha provocado el cambio';
comment on column public.reglamentos.temporadas_min is 'Temporadas que dura como mínimo, aunque la presión esté llena';
comment on column public.reglamentos.temporadas_max is 'Temporadas que dura como máximo, aunque no haya presión';
comment on column public.reglamentos.repostaje is 'Se sale con la gasolina de la primera tanda y se reposta en las paradas';
comment on column public.reglamentos.cambio_neumaticos is 'false: un juego para toda la carrera (solo se cambia por lluvia o daños)';
comment on column public.reglamentos.energia is 'bateria (la híbrida de hoy), kers (unos segundos de potencia por vuelta) o ninguna';
comment on column public.reglamentos.ayuda_adelantar is 'A menos de un segundo del de delante: modo (energía extra), drs (alerón trasero) o ninguna';
comment on column public.reglamentos.peso_coche is 'Parte del resultado que pone el coche: 0.8 = 80 % coche, 20 % piloto';
comment on column public.reglamentos.velocidad_punta is 'Cuánto la premian los circuitos: 1 = normal, 1.4 = un 40 % más (igual en aceleracion, frenada y curvas)';
comment on column public.reglamentos.diseno_aero is 'Cuánto rinden los diseños de aerodinámica: 1 = normal, 0.35 = casi congelado (igual en motor y chasis)';
comment on column public.reglamentos.coste_piezas is '1 = normal, 1.4 = un 40 % más caras';
comment on column public.reglamentos.fiabilidad is 'Se suma a la fiabilidad de las piezas: 0.04 = 4 puntos más, -0.05 = 5 menos';
comment on column public.reglamentos.desgaste_piezas is '1 = normal, 1.3 = se gastan un 30 % más';
comment on column public.reglamentos.tope_gasto is 'En dólares por temporada; 0 = sin tope';
comment on column public.reglamentos.dinero_desarrollo is 'En dólares, lo que recibe cada equipo al empezar la temporada';
comment on column public.reglamentos.sede_tunel is 'Cuánto vale ese edificio de la sede con este reglamento: 1 = normal (igual en las demás sede_…)';

create table public.normas (
  id text primary key check (id ~ '^[a-z0-9-]+$'),
  tipo text not null default 'puntos' check (tipo in ('puntos','dinero','desarrollo','calendario')),
  nombre text not null,
  descripcion text not null default '',
  activo boolean not null default true,
  probabilidad numeric not null default 1 check (probabilidad >= 0),
  puntos int[],
  punto_pole boolean,
  punto_vuelta_rapida boolean,
  ultima_doble boolean,
  factor_tope numeric check (factor_tope > 0 and factor_tope <= 5),
  diferencia_premios numeric check (diferencia_premios between 0 and 1.9),
  ayuda_tunel numeric check (ayuda_tunel between 0 and 3),
  factor_desarrollo numeric check (factor_desarrollo between 0 and 5),
  orden int not null default 1000,
  notas text
);
comment on table public.normas is 'Propuestas que se pueden votar al final de cada temporada (sale una al azar entre las que cambiarían algo). Una columna vacía es algo que la propuesta no toca.';
comment on column public.normas.tipo is 'calendario = cambia un circuito del calendario por uno que esté fuera; el resto cambia las normas que lleve rellenas';
comment on column public.normas.puntos is 'Puntos por posición, del primero en adelante: {25,18,15}';
comment on column public.normas.factor_tope is 'Sobre el tope de gasto del reglamento: 0.75 = un 25 % menos';
comment on column public.normas.diferencia_premios is 'Lo que separa los premios de constructores: 1 = de 30 a 10 M, 0 = 20 M para todos, 1.5 = de 35 a 5 M';
comment on column public.normas.ayuda_tunel is 'Cuánto ayuda el reparto de horas de túnel a los últimos: 1 = como siempre, 0 = las mismas para todos';
comment on column public.normas.factor_desarrollo is 'Sobre el dinero de desarrollo del reglamento: 1.25 = un 25 % más';

create table public.reglamento_presion (
  id text primary key check (id in ('dominio','aburrimiento','dinero','seguridad','desgaste')),
  nombre text not null,
  descripcion text not null default '',
  activo boolean not null default true,
  puntos_temporada numeric not null check (puntos_temporada >= 0),
  desde numeric not null,
  hasta numeric not null,
  orden int not null default 1000,
  notas text,
  check (desde <> hasta)
);
comment on table public.reglamento_presion is 'Lo que presiona a la FIA para cambiar el reglamento: al sumar 100 puntos, la temporada siguiente es la última. dominio = parte de las victorias que se lleva un equipo; aburrimiento = adelantamientos por coche y carrera; dinero = parte de los equipos con menos de 10 M; seguridad = parte de los coches que abandonan; desgaste = temporadas con el mismo reglamento.';
comment on column public.reglamento_presion.puntos_temporada is 'Los puntos que suma como mucho en una temporada';
comment on column public.reglamento_presion.desde is 'Con este valor no suma nada…';
comment on column public.reglamento_presion.hasta is '…y con este, lo máximo (puede ser el menor: menos adelantamientos, más aburrimiento)';

-- Solo las lee el servidor (con su clave de servicio).
alter table public.reglamentos enable row level security;
alter table public.normas enable row level security;
alter table public.reglamento_presion enable row level security;
revoke all on public.reglamentos, public.normas, public.reglamento_presion from anon, authenticated;
