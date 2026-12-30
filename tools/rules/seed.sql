insert into public.reglamentos (id, nombre, descripcion, probabilidad, responde_a, temporadas_min, temporadas_max, repostaje, cambio_neumaticos, energia, ayuda_adelantar, peso_coche, velocidad_punta, aceleracion, frenada, curvas_rapidas, curvas_lentas, diseno_aero, diseno_motor, diseno_chasis, coste_piezas, fiabilidad, desgaste_piezas, tope_gasto, dinero_desarrollo, sede_tunel, sede_motores, sede_chasis, sede_pilotos, sede_fabrica, sede_pista, sede_comercial, sede_datos, orden) values
  ('reg-2026', 'Reglamento 2026', 'Coches nuevos y equilibrados: ninguna estadística manda y el coche decide el 80 % del resultado. Tope de gasto moderado.', 1, array['dinero']::text[], 2, 6, false, true, 'bateria', 'modo', 0.8, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 1, 70000000, 40000000, 1, 1, 1, 1, 1, 1, 1, 1, 10),
  ('v10', 'Era V10', 'Vuelven el repostaje y los motores gritones y frágiles: la velocidad punta manda y el piloto pesa más que nunca. Sin DRS ni híbrido, adelantar es cosa tuya.', 1, array['dinero', 'dominio']::text[], 2, 6, true, true, 'ninguna', 'ninguna', 0.65, 1.45, 1.1, 1, 0.9, 0.85, 0.9, 1.25, 1, 0.8, -0.05, 1.3, 0, 50000000, 0.8, 1.35, 1, 1.25, 1, 1.35, 1.15, 0.75, 20),
  ('v8', 'V8 congelados', 'El motor queda congelado y llegan el KERS y el DRS: el desarrollo se va a la aerodinámica y las curvas rápidas. Piezas fiables y duraderas.', 1, array['aburrimiento', 'seguridad']::text[], 2, 6, false, true, 'kers', 'drs', 0.75, 0.8, 1, 1, 1.35, 1.1, 1.3, 0.35, 1, 1, 0.04, 0.8, 0, 45000000, 1.5, 0.4, 1, 1, 1, 0.7, 1, 1.1, 30),
  ('hybrid', 'Era híbrida', 'Unidades de potencia complejísimas: motor y aceleración lo son todo, el coche decide el 88 %. Piezas caras y delicadas.', 1, array['desgaste']::text[], 2, 6, false, true, 'bateria', 'drs', 0.88, 1.2, 1.4, 1, 1, 0.9, 1, 1.4, 0.95, 1.4, -0.06, 1.1, 0, 40000000, 1, 1.6, 0.9, 0.85, 1.2, 1.35, 0.9, 1.2, 40),
  ('ground-effect', 'Efecto suelo', 'El suelo genera la carga: curvas rápidas y frenada, túnel de viento y chasis al máximo valor. Tope de gasto estricto.', 1, array['aburrimiento', 'dinero']::text[], 2, 6, false, true, 'bateria', 'drs', 0.8, 1, 1, 1.15, 1.4, 0.9, 1.2, 0.9, 1.15, 1.1, 0, 1, 50000000, 45000000, 1.3, 0.9, 1.3, 1.1, 1, 1, 1, 1.15, 50),
  ('sustainable', 'Combustible sostenible', 'Recuperación de energía en frenada y aceleración, reglas económicas muy duras y más peso del piloto. El simulador vale oro.', 1, array['dinero', 'seguridad']::text[], 2, 6, false, true, 'bateria', 'modo', 0.72, 0.85, 1.2, 1.25, 1, 1, 1, 1.1, 1.05, 0.9, 0.03, 0.9, 40000000, 35000000, 1, 1.1, 1, 1.35, 1.2, 0.85, 0.85, 1.2, 60),
  ('turbo-80', 'Turbos de los 80', 'Vuelven los turbos salvajes y el repostaje: aceleración brutal, frenadas imposibles y motores que revientan. Sin tope de gasto y con mucho piloto.', 0.8, array['desgaste', 'dominio']::text[], 2, 6, true, true, 'ninguna', 'ninguna', 0.68, 1.25, 1.45, 1.1, 0.75, 1, 0.85, 1.45, 1, 0.9, -0.08, 1.4, 0, 50000000, 0.75, 1.6, 1, 1.2, 1.1, 1.4, 1.1, 0.7, 70),
  ('active-suspension', 'Suspensión activa', 'El chasis piensa solo: la suspensión copia el asfalto, las curvas lentas y la frenada mandan y el taller de chasis vale oro. Muy caro.', 0.8, array['desgaste', 'seguridad']::text[], 2, 6, false, true, 'ninguna', 'ninguna', 0.86, 0.8, 1, 1.25, 1.1, 1.4, 1, 0.8, 1.45, 1.3, -0.02, 1, 0, 45000000, 1.05, 0.8, 1.6, 0.85, 1.2, 1, 1, 1.3, 80),
  ('one-set', 'Un juego por carrera', 'Como en 2005: las gomas de la salida tienen que llegar a meta y en boxes solo se reposta. Gana quien cuida el coche; los frenos y la suspensión mandan.', 0.8, array['dinero', 'seguridad']::text[], 2, 6, true, false, 'ninguna', 'ninguna', 0.7, 1.1, 0.85, 1.3, 1, 1.15, 1, 1.1, 1.2, 0.85, 0, 1.1, 60000000, 40000000, 1, 1.1, 1.25, 1.2, 1, 1, 1, 1.35, 90)
on conflict (id) do nothing;

insert into public.normas (id, tipo, nombre, descripcion, probabilidad, puntos, punto_pole, punto_vuelta_rapida, ultima_doble, factor_tope, diferencia_premios, ayuda_tunel, factor_desarrollo, orden) values
  ('puntos-actuales', 'puntos', 'Puntos actuales', '25 puntos al ganador y puntúan los diez primeros.', 1, array[25, 18, 15, 12, 10, 8, 6, 4, 2, 1], null, null, null, null, null, null, null, 10),
  ('puntos-90', 'puntos', 'Puntos de los 90', 'Solo puntúan los seis primeros: 10, 6, 4, 3, 2 y 1.', 1, array[10, 6, 4, 3, 2, 1], null, null, null, null, null, null, null, 20),
  ('puntos-2003', 'puntos', 'Puntos de 2003', 'Puntúan los ocho primeros y ganar vale poco más que ser segundo: 10, 8, 6, 5, 4, 3, 2 y 1.', 1, array[10, 8, 6, 5, 4, 3, 2, 1], null, null, null, null, null, null, null, 30),
  ('puntos-quince', 'puntos', 'Puntos hasta el 15.º', 'Puntúan quince coches: los equipos de atrás dejan de irse a casa con las manos vacías.', 1, array[30, 24, 20, 17, 15, 13, 11, 9, 7, 6, 5, 4, 3, 2, 1], null, null, null, null, null, null, null, 40),
  ('punto-pole', 'puntos', 'Un punto por la pole', 'El que salga primero se lleva un punto extra.', 1, null, true, null, null, null, null, null, null, 50),
  ('sin-punto-pole', 'puntos', 'Quitar el punto de la pole', 'Salir primero deja de dar puntos.', 1, null, false, null, null, null, null, null, null, 60),
  ('punto-vuelta-rapida', 'puntos', 'Un punto por la vuelta rápida', 'Un punto extra para la vuelta más rápida, si acaba en los puntos.', 1, null, null, true, null, null, null, null, null, 70),
  ('sin-punto-vuelta-rapida', 'puntos', 'Quitar el punto de la vuelta rápida', 'La vuelta más rápida deja de dar puntos.', 1, null, null, false, null, null, null, null, null, 80),
  ('ultima-doble', 'puntos', 'Última carrera con puntos dobles', 'El último Gran Premio reparte el doble de puntos.', 1, null, null, null, true, null, null, null, null, 90),
  ('ultima-normal', 'puntos', 'Quitar los puntos dobles', 'La última carrera vuelve a valer lo mismo que las demás.', 1, null, null, null, false, null, null, null, null, 100),
  ('tope-bajo', 'dinero', 'Bajar el tope de gasto', 'Un 25 % menos para diseños, reparaciones y coche nuevo.', 1, null, null, null, null, 0.75, null, null, null, 110),
  ('tope-alto', 'dinero', 'Subir el tope de gasto', 'Un 30 % más para diseños, reparaciones y coche nuevo.', 1, null, null, null, null, 1.3, null, null, null, 120),
  ('tope-normal', 'dinero', 'Volver al tope de gasto del reglamento', 'El tope vuelve a ser el que marca el reglamento.', 0.6, null, null, null, null, 1, null, null, null, 130),
  ('premios-repartidos', 'dinero', 'Premios más repartidos', 'El campeón de constructores cobra 24 M y el último, 16 M.', 1, null, null, null, null, null, 0.4, null, null, 140),
  ('premios-campeon', 'dinero', 'Premios para los mejores', 'El campeón de constructores cobra 35 M y el último, 5 M.', 1, null, null, null, null, null, 1.5, null, null, 150),
  ('premios-normales', 'dinero', 'Volver a los premios de siempre', 'El campeón de constructores cobra 30 M y el último, 10 M.', 0.6, null, null, null, null, null, 1, null, null, 160),
  ('tunel-ultimos', 'desarrollo', 'Más túnel para los últimos', 'Los líderes pierden horas de túnel de viento y los de atrás las ganan.', 1, null, null, null, null, null, null, 1.7, null, 170),
  ('tunel-igual', 'desarrollo', 'El mismo túnel para todos', 'Todos los equipos reciben las mismas horas de túnel de viento.', 1, null, null, null, null, null, null, 0, null, 180),
  ('tunel-normal', 'desarrollo', 'Volver al reparto de túnel de siempre', 'Los líderes, algo menos de túnel; los últimos, algo más.', 0.6, null, null, null, null, null, null, 1, null, 190),
  ('desarrollo-mas', 'desarrollo', 'Más dinero de desarrollo', 'Cada equipo empieza la temporada con un 25 % más para diseñar piezas.', 1, null, null, null, null, null, null, null, 1.25, 200),
  ('desarrollo-menos', 'desarrollo', 'Menos dinero de desarrollo', 'Cada equipo empieza la temporada con un 25 % menos para diseñar piezas.', 1, null, null, null, null, null, null, null, 0.75, 210),
  ('desarrollo-normal', 'desarrollo', 'Volver al dinero de desarrollo de siempre', 'La cantidad que marca el reglamento.', 0.6, null, null, null, null, null, null, null, 1, 220),
  ('cambio-circuito', 'calendario', 'Cambiar un circuito', 'Un Gran Premio deja el calendario y entra otro en su lugar.', 2.5, null, null, null, null, null, null, null, null, 230)
on conflict (id) do nothing;

insert into public.reglamento_presion (id, nombre, descripcion, puntos_temporada, desde, hasta, orden) values
  ('dominio', 'Dominio', 'Un solo equipo lo gana casi todo', 34, 0.35, 0.9, 10),
  ('aburrimiento', 'Aburrimiento', 'Pocos adelantamientos en las carreras', 26, 8.5, 4, 20),
  ('dinero', 'Dinero', 'Equipos con la caja casi vacía', 24, 0.05, 0.5, 30),
  ('seguridad', 'Seguridad', 'Demasiados accidentes y averías', 22, 0.07, 0.25, 40),
  ('desgaste', 'Desgaste', 'El reglamento se va quedando viejo', 30, 0, 4, 50)
on conflict (id) do nothing;
