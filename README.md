# Motorsport Manager (Godot 4.7 · C# · móvil)

> El nombre visible es `config/name` (`project.godot`) y `package/name` (`export_presets.cfg`). Por dentro sigue siendo `demo-racing` a propósito: el paquete `com.sailex.demoracing` (actualizaciones y entrada con Google), el ensamblado, el APK y la carpeta de datos del PC (`config/custom_user_dir_name`), para no perder partidas ni sesiones. El logo y el icono se dibujan con `python tools/logo/make_logo.py` y después `python tools/make_icons.py` (iconos de Android).

Port a Godot del simulador de carreras web (`MotorsportManagerRaceSimulatorDemo`), en 3D low poly con los kits de Kenney y pensado para Android.


## Generar la APK para probar en el móvil

Requisitos (una sola vez):

1. **Godot 4.7.2 .NET** (la versión "Mono/.NET" del editor) y el **SDK de .NET 9** (el proyecto apunta a net9.0 porque la exportación Android de Godot lo exige).
2. **Plantillas de exportación**: en Godot, *Editor → Gestionar plantillas de exportación → Descargar e instalar* (las de 4.7.2 .NET).
3. **JDK 17** (por ejemplo Eclipse Temurin 17).
4. **Android SDK**: lo más sencillo es instalar Android Studio y, en *SDK Manager*, marcar *Android SDK Platform 34/35*, *Build-Tools*, *Platform-Tools* y *Command-line Tools*.
5. En Godot, *Editor → Configuración del editor → Exportar → Android*: rellena **Java SDK Path** (carpeta del JDK 17) y **Android SDK Path** (normalmente `C:\Users\<tú>\AppData\Local\Android\Sdk`). Godot crea solo el keystore de depuración.

Exportar:

- El proyecto ya trae el preset **Android** (`export_presets.cfg`: arm64-v8a, paquete `com.sailex.demoracing`, incluye `data/*.json`, excluye `tests/` y `tools/`).
- Desde el editor: *Proyecto → Exportar… → Android → Exportar proyecto*, marca **Exportar con depuración** y guarda `build/demo-racing.apk`.
- Desde la línea de comandos (con el editor .NET en el PATH):

  ```bash
  godot --headless --path . --export-debug "Android" build/demo-racing.apk
  ```

Instalar en el teléfono:

- Por cable: activa *Opciones de desarrollador → Depuración USB* y ejecuta `adb install -r build/demo-racing.apk`.
- O copia el `.apk` al móvil y ábrelo (permite "instalar apps de origen desconocido").
- Atajo: con el móvil conectado por USB, el botón de Android que aparece arriba a la derecha del editor (*Despliegue con un clic*) exporta, instala y abre el juego.

Si falla la exportación, lo habitual es una ruta mal puesta del JDK/SDK o que falten las plantillas .NET de la misma versión que el editor.

## Suelo en las cuestas, terraplenes y pianos en las horquillas

- **Suelo bajo la pista en las subidas** (`TrackLayout.Slab`): el terreno se ajustaba a la pista con un radio alrededor de cada punto de la línea central, así que en una cuesta cada celda tomaba la altura de un punto unos metros más arriba o más abajo y luego otra la recortaba: en la subida a Remus el suelo quedaba más de un metro por debajo del asfalto (y casi tres en Raidillon, en Spa). Ahora cada celda toma la altura del tramo de pista que tiene al lado (su sección transversal, con la pendiente) y solo del tramo más cercano. Huecos máximos en el borde: Austria 1,5 → 0,6 m, Spa 2,7 → 1,3 m, Barcelona 1,1 → 0,9 m.
- **Bordes de la pista** (`TrackLayout.Edges.cs`): muchas curvas lentas son más cerradas que el ancho de la pista, y por dentro un desplazamiento normal de la línea central se pliega. `OffsetLine` recorta el pliegue por el punto donde la línea se cruza consigo misma y redondea la esquina que queda. De ahí salen asfalto, líneas blancas, arcenes, pianos, terraplenes y barreras, así que todo rodea la curva a la par. En las curvas la pista se monta en piezas cuatro veces más cortas (`Sub`), para que el borde sea una curva y no una cadena de rectas.
- **Terraplenes** (`BuildEmbankments`): una franja de hierba a la altura de la pista desde el arcén hasta pasada la barrera, y de ahí un talud hasta el suelo, solo donde el suelo queda por debajo. Si hay otro tramo de pista al lado, llega hasta donde cabe. No en Mónaco (ahí están los muros de contención).
- **Pianos** (`AddF1Kerbs`, `KerbPath`): siguen el borde de la pista, con el ancho por debajo del radio de la curva para que no se plieguen, y se estrechan poco a poco al acabar, donde no caben o donde corre el pit lane.
- **Escapatorias**: la grava se estrecha hacia la pista en los dos extremos en vez de acabar cortada.
- **Barreras** (`AddTrackWalls`, `LayTyreWalls`): una línea a cada lado de la vuelta, con las esquinas redondeadas. Se aparta poco a poco antes de una escapatoria (`WallDistances`) y se corta solo donde hay un edificio, el muro de boxes u otro tramo de pista. La altura también cambia poco a poco, así que no quedan trozos sueltos ni caídos. Las vallas publicitarias y los focos se ponen siempre por detrás.
- Mónaco conserva su escena horneada y su guardarraíl (`LayGuardrail`).
- Las sombras no eran la causa: el asfalto y el suelo no proyectan sombra (solo la reciben) y con o sin sombras se veía igual.

## Accidentes y safety car (`IncidentModel`)

Ya no hay ningún accidente programado (antes un coche siempre se salía en la vuelta 2 y el safety car salía el 60 % de las veces). Ahora los accidentes salen de lo que pasa en pista:

- **Salidas de pista**: cuando un piloto se va fuera (`MistakeKind.OffTrack`, peleando una posición o solo con lluvia) normalmente vuelve a la pista; a veces acaba en las barreras. Es más probable cuanto más rápida es la curva, el doble con lluvia, menos con un piloto regular y mucho más en un circuito urbano sin escapatoria (Mónaco).
- **Primera vuelta**: con el pelotón apretado en las primeras frenadas, un coche pegado a otro puede tocarle (sobre todo en la T1 y con pilotos agresivos): casi siempre es un trompo y a veces un abandono.
- **Averías** (ligas): de vez en cuando el coche no llega a boxes y se para en la pista.
- **Dirección de carrera** decide según dónde y cómo: un coche en la grava o la hierba suele necesitar solo bandera amarilla mientras lo retiran (25-50 s); en las barreras, en una curva rápida, en la primera vuelta, con lluvia o en un circuito urbano hay más probabilidad de **VSC** (todos a un 62 % del ritmo, sin adelantar, una vuelta o dos) o de **safety car** (tras unos segundos de amarilla). Un segundo accidente solo puede empeorar la situación.
- El coche se queda donde se salió: en la escapatoria si la curva tiene, si no junto a las barreras por el exterior de la curva.
- En 88 carreras de prueba de 30 vueltas: unos 0,65 accidentes por carrera, algo más de la mitad de las carreras limpias, safety car en una de cada cuatro y VSC en una de cada cinco o seis (`dotnet run -- incidents 88` en `tests/SimTests`).

## Banderas de los comisarios, accidentes y casco del piloto (v34)

- **Comisarios con bandera** (`MarshalFlags`): cada puesto tiene un comisario que, cuando toca, cambia a la pose con el brazo levantado (`marshal_flag.glb`) y agita la bandera (`flag.glb`, ondea y se balancea con un shader): **amarilla** en los puestos cercanos a un accidente (en todos con safety car o VSC), **roja** en todos con bandera roja y **azul** en el puesto más cercano a un coche que va a ser doblado.
- **Accidentes**: cuando un coche se queda parado, al segundo y medio (cuando ya ha terminado de deslizarse) aparecen cuatro comisarios a su alrededor empujándolo; a los 12 s de carrera (tiempo real, con la carrera en marcha, a cualquier velocidad) se retiran el coche y los comisarios. Arreglado de paso: el coche se iba a la escapatoria de la primera curva de la lista en vez de la de la curva donde se salía.
- **Casco del piloto** (`driver_helmet.glb`, 190 triángulos, hecho con `make_circuit_props.py`): dentro del cockpit del F1, bajo el halo, con el color del equipo, una franja de color propia de cada piloto y la visera oscura.

## Cómo abrirlo

1. Abre el proyecto con **Godot 4.7.2 .NET (mono)**. Es necesario tener instalado el **SDK de .NET 8** o superior.
2. La primera vez, pulsa el martillo (**Build**) arriba a la derecha y después **F5**.
3. En el escritorio, el ratón emula el táctil: arrastra para girar o desplazar la cámara y usa la rueda para el zoom.

## Controles

| Acción | Cómo |
|---|---|
| Seguir a un coche | Toca su fila en la torre de tiempos |
| Intervalo / diferencia al líder | Toca la cabecera de la torre |
| Cámara | **COCHE · TV · MAPA** |
| Girar / desplazar | Arrastrar con un dedo |
| Zoom | Pellizco con dos dedos (rueda del ratón) |
| Velocidad | 1x · 2x · 4x · 8x |
| Circuito | **CIRCUITO ›**: recorre los 8 circuitos |

## Arquitectura

```
src/
  Simulation/   Motor puro en C#, determinista y sin dependencias de Godot (port del TS)
                RaceEngine, CarSimulator, TrafficModel (colisiones y adelantamientos),
                SafetyCarController, RaceOrderCalculator, RaceStatusMachine,
                SeededRandom (mulberry32, mismos números que en JS)
  Domain/       Equipos, pilotos y circuitos (TrackGeometry: corner factor, pit lane, grava;
                TrackElevation: alturas). TrackData.Generated.cs = circuitos desde los SVG
  Game/         Capa Godot: RaceController (escena), TrackBuilder (pista procedural + props),
                CarView, RaceCamera, RaceHud
tests/SimTests  Tests de la simulación sin Godot
tools/          Script de Node que regenera los circuitos a partir de los SVG de la web
```

El contrato sigue siendo el mismo que en la web: `RaceEngine → RaceSnapshot → vista`. El motor no tiene temporizador: `RaceController` lo llama a 10 Hz y la vista interpola entre snapshots a los FPS del dispositivo.

### Colisiones: modelo de tráfico (no un motor de físicas)

Un motor de físicas (Jolt) rompería lo que hace útil al simulador: misma semilla = misma carrera, y poder llevarlo a un servidor con autoridad. En su lugar, `TrafficModel` aplica las ideas de los modelos de simulación de tráfico (seguimiento de coche tipo IDM y cambio de carril tipo MOBIL):

- Cada coche tiene un carril lateral (izquierda, trazada o derecha) y nunca puede acercarse a menos de un hueco mínimo de un coche con el que se solape lateralmente.
- Si llega al alerón de otro coche, busca un carril libre (mirando delante y detrás) y se abre para adelantar. Si alguien ocupa ese hueco, aborta la maniobra.
- Con el safety car en pista no se adelanta y los coches vuelven a fila india en cuanto hay sitio.

Los huecos se miden por el carril de cada coche, teniendo en cuenta la curvatura: por el interior de una horquilla el recorrido es más corto, así que dos coches allí están más cerca de lo que indica la trazada central. Al final de cada paso hay además una pasada de seguridad que separa a cualquier coche que se haya metido encima de otro. Los tests lo verifican: 30 vueltas en los 8 circuitos sin un solo solape, y con más de 130 adelantamientos por carrera.

### Alturas

Montmeló sigue su perfil real (unos 30 m, ver abajo). Las alturas están exageradas porque el circuito 3D es unas 15 veces más pequeño que el real. Silverstone y Mónaco siguen también su perfil real (ver abajo). Los 13 circuitos siguen ya su perfil real; el último fue Interlagos (`tools/brasil/make_brasil.py`): 43 m, medidos en el relieve SRTM, desde la cresta de antes de la S de Senna hasta Descida do Lago. El terreno, la vegetación, las gradas y los coches (con cabeceo) siguen la altura.

### Cambios respecto a la web

- **Parrilla escalonada**: antes los 20 coches salían apilados en la línea de meta.
- **Bug corregido en la parada de prueba**: a x8, un tick podía saltarse el box y el coche se quedaba en "BOX" para siempre.
- **Bug corregido en el final de carrera**: una carrera que terminaba con el safety car en pista no llegaba nunca a la bandera a cuadros.
- **Textos en español.**
- **Colisiones**: los coches ya no se atraviesan (ver arriba).

## Trazado: el SVG como inspiración

A la escala del juego, las horquillas reales eran más cerradas que el propio ancho de la pista, y las piezas del kit se aplastaban y se cortaban. Por eso el trazado que se dibuja es una versión suavizada del real (`TrackGeometry.SmoothToMinRadius`):

- Ninguna curva baja de unos 6 m de radio, lo mínimo que admiten los pianos interiores sin deformarse.
- Si las dos rectas de una horquilla están demasiado juntas para abrirla, el circuito entero se amplía (hasta ×2,2) y se vuelve a suavizar.

El circuito no es idéntico al real, pero todas las piezas encajan. Las velocidades y frenadas siguen calculándose con el trazado real, así que cada circuito conserva su carácter.

## Frenada y tráfico (v7)

- **Perfil de velocidad**:
  - Se calcula sobre el trazado que se ve, con la misma escala en todos los circuitos, así que dos curvas del mismo tamaño se toman a la misma velocidad.
  - La frenada depende de la velocidad: unos 3,2 g a 330 km/h y unos 1,9 g a baja velocidad. Antes era de 4,6 g fijos.
  - Una media móvil de unos 60 m suaviza el momento en que se empieza a frenar y a acelerar.
  - Resultado: una frenada fuerte dura unos 3 s, frente a algo más de 1 s antes.
- **Seguimiento (tipo IDM)**:
  - Un coche más rápido detecta al de delante desde unos 4 cuerpos de distancia.
  - A partir de ahí iguala su ritmo y va cerrando el hueco poco a poco (τ ≈ 0,9 s), en vez de frenar en seco al llegar a la distancia mínima.
  - Esto evita los tapones en las frenadas.

## Operadores de cámara de TV

Las cámaras de TV junto a la pista tienen ahora su operador (`TvCrews`), sobre una plataforma con trípode (`tv_platform.glb`, `tv_camera.glb`, de `make_tv_camera.py`; el operador es `cameraman_*` de `make_people.py`).

- **Animación**: cada uno elige un coche, gira e inclina la cámara con él y camina alrededor del trípode; cuando se aleja, vuelve a por el siguiente. Sin coches, mira a la pista y se lleva la mano al auricular. Respiran y cambian el peso de pie.
- **Luz roja**: la lleva encendida la cámara más cercana de las que filman al coche que sigues.
- **Dónde están**: en las cámaras del kit (`camera_exclusive`, en `Decorado / Camaras TV`) de cada `.blend`; el juego las sustituye al cargar, así que se mueven en Blender. Si una queda dentro de una grada, sobre la barrera, junto a un comisario o sin vista a la pista, pasa al hueco libre más cercano detrás de la barrera (`AddTvCrews`). En Mónaco no se mueven: la que da a una fachada no se pone.

## Entrada y salida de boxes sin césped encima

En la salida de boxes de Barcelona el césped tapaba el carril: el talud de la curva de al lado caía encima y el arcén de la recta lo cortaba en diagonal al incorporarse.

- **Rampas del pit lane** (`AddPitTapers`, `PitTapers`): asfalto y una línea blanca a cada lado, del mismo ancho que en los garajes y a la altura de la pista, muestra a muestra. La línea de la pista sigue sin cortes y el carril termina en ella. El arcén de ese lado pasa a ser la cuña de césped entre los dos.
- **Terraplenes** (`BuildEmbankments`): el talud de otro tramo se detiene antes del pit lane.
- **Muro de boxes**: sigue más allá de los garajes mientras haya sitio junto a la línea del carril.
- **Barrera** (`ClosePitTaper`): en la salida se une a la del tramo de al lado en vez de acabar suelta (solo en los circuitos con paddock completo, como Barcelona).
- **Arco de salida** (`StartLightsGantry.MovePylon`): donde la meta cae en la rampa del pit lane, el poste de ese lado va al otro lado del carril (en Yas Marina y Brasil estaba en medio). La tabla y las luces siguen sobre la pista.
- **Meta en la rampa**: ahí no se pone la pieza de salida del kit (traía su propio arcén y le faltaba una línea blanca), sino la pista normal con la línea de meta pintada.
- **Carteles** (`TracksideSigns`): los de frenada y los de modo ya no se colocan sobre el pit lane.
- Lo llevan todos los circuitos menos Mónaco, que no cambia.

## Gradas con base propia (sin césped de relleno)

Antes cada módulo de grada llevaba un montículo de hierba que subía hasta el 55 % de su altura por detrás, aunque el terreno estuviera a ras. Ahora la grada se adapta al terreno, y no al revés:

- **Base de hormigón** (`AddStandBase`): las paredes bajan desde el suelo de la grada hasta el terreno y lo siguen punto a punto, con un pilar bajo cada columna de acero. Vale igual para llano, cuesta y curva. Los costados se cierran en los extremos y donde el módulo de al lado está a otra altura.
- **Altura** (`StandBaseHeight`): cada módulo va a la altura de la pista, y sube solo si el terreno taparía el antepecho o asomaría entre los asientos. Una colina sí puede cubrir el muro de atrás.
- **Trasera nueva** en `stand_open`, `stand_roof` y `stand_sails` (`make_circuit_props.py`): galería acristalada entre dos vigas y banda roja.
- **Escaleras** (`stand_stairs.glb`, `AddStandStairs`): uno de cada tres módulos tiene escalera y puerta por detrás. La escalera se estira para que el primer escalón pise el terreno. No se pone si el desnivel es grande, si el terreno tapa el muro o si queda junto a la pista.
- `BuildFoundations` se salta estas gradas (`Structure.OwnBase`); boxes, paddock y monumentos conservan su plataforma. Son unos 11.500 triángulos menos por circuito de media.
- **Las gradas del juego son siempre las generadas** (`UseBakedScenery` descarta la malla `Grandstands` del `.glb`): público y focos se apoyan en ellas y siguen los modelos actuales de `assets/props`. Cambiar la colección Gradas en Blender ya no tiene efecto.
- **Nada flota** (`TrackBuilder.Settle.cs`): con el escenario ya montado, carteles, banderas, placas de frenada, paneles LED y comisarios bajan hasta el suelo que de verdad se dibuja debajo.
- **En los `.blend`**: solo se han sustituido las colecciones Gradas y Cimientos, con la orden nueva `sustituir`, que deja intacto todo lo demás:
  1. `godot --path . -- --bake-track=<id> --bake-out=/tmp/<id>.glb`
  2. `blender -b tools/blender/tracks/<id>.blend -P tools/blender/tracks/track_blend.py -- sustituir <id> /tmp/<id>.glb Gradas Cimientos`
  3. `tools/blender/tracks/exportar.sh <id>`

## Gradas modulares estilo F1 y entradas a boxes limpias (v33)

- **Gradas por módulos** (`stand_open.glb`, `stand_roof.glb`, `stand_sails.glb`, ~300 triángulos cada uno, hechos con `make_circuit_props.py`): módulos de 8 m con antepecho elevado con banda roja, 12 filas de asientos azules en grada de hormigón, estructura de acero detrás y, según el tipo, sin techo, con tejado voladizo o con velas tipo jaima. Se encadenan uno al lado de otro a lo largo de todo el tramo de cada bloque de gradas, cada uno girado hacia la pista, así que forman tribunas tan largas como haga falta y siguen las curvas (`AddModularStand`). Los laterales van cerrados con el perfil de la grada. Tipos: `Open` → sin techo, `Covered`/`Awning` → tejado, `Sails` → velas. Si faltan los modelos se vuelve a las gradas de Kenney.
- El público se reparte por las 12 filas de cada módulo (`CrowdBuilder.AddModuleStand`) y se agrupa por cuadros del mapa de 20 unidades (ver «Rendimiento de los circuitos»).
- **Entrada y salida de boxes**: las rampas del pit lane ya no son piezas del kit (se veían la hierba de sus bordes y los cortes en diente de sierra). Ahora son una cinta de asfalto con líneas blancas generada a medida (`PitRibbon`), justo por debajo del asfalto del circuito: donde se solapan la tapa la pista y el pit lane sale limpio desde la línea del borde. En la zona de garajes siguen las piezas del kit.
- `PitEntryMarker` / `PitExitMarker`: nodos vacíos en la entrada y salida de boxes, útiles para cámaras.

## Props de Bahréin hechos en Blender (v30)

Inspirados en el low-poly de Bahréin de Sketchfab (rickythunder), creados con un script propio (`tools/blender/make_circuit_props.py`) en `assets/props/`:

- `sakhir_tower.glb` (~1.350 triángulos): la torre de Sakhir, con podio, fuste blanco con bandas de cristal y aletas, mirador acampanado de cristal, tejado en disco y antena. Sustituye a la torre montada con piezas de Kenney.
- `stand_canopy.glb` (108 triángulos): toldos de vela blancos con picos, al estilo de las jaimas de la tribuna principal. Va encima de las gradas abiertas de la recta y la curva 1 de Bahréin (tipo `Sails`).
- `floodlight_mast.glb` (164 triángulos): torre de focos esbelta con una batería de 8 focos emisivos inclinada hacia la pista. Sustituye a `lightPostLarge` en los circuitos nocturnos.
- `tyre_wall_red.glb` / `tyre_wall_white.glb` (~400 triángulos): tramo de 4 m de **barrera de neumáticos** (pilas de tres neumáticos con el hueco visible arriba, sujetas con una banda roja o blanca) con la valla de protección detrás (postes inclinados hacia la pista, malla semitransparente y cables). Bordea todos los circuitos por los dos lados: pasados los pianos y la hierba, y al final de la grava en las escapatorias (sustituye a los bloques de barrera de Kenney y al muro de hormigón). No se pone junto al pit lane (ya está el muro de boxes) ni donde otro tramo de pista o un edificio quedan demasiado cerca. Los tramos se encadenan punto a punto siguiendo las curvas, alternan colores y van en grupos de 40 para que el motor descarte lo que queda fuera de cámara (`AddTrackWalls`). `track_wall.glb` (muro de hormigón) se queda en la carpeta por si se quiere volver a usar.
- `pitwall_segment.glb` / `pitwall_stand.glb` (`tools/blender/make_pitwall.py`): el **muro de boxes**. Cada tramo de 4 m lleva un muro de hormigón blanco con una franja pintada y una albardilla, y encima la valla antiescombros inclinada hacia la pista. Detrás del muro hay una **cabina por equipo** con los ingenieros: plataforma elevada con escalones desde el pit lane, un escritorio con una fila de monitores, cuatro ingenieros en taburetes altos con cascos, mamparas laterales, panel trasero y tejado con el color del equipo (el material `TeamColor` se pinta en el juego con el color de cada escudería) y un mástil GPS. Las 11 cabinas se reparten a lo largo de la recta de boxes de todos los circuitos (`AddPitWall`). Si faltan los modelos, se usa el `barrierWall` del kit.
- `start_lights.glb` (472 triángulos): los cinco módulos de luces rojas colgados del arco de salida, cada uno como nodo `Lamp_1`…`Lamp_5`. `StartLightsGantry` los enciende uno a uno con el semáforo de la carrera y los apaga a la vez; está en todos los circuitos.
- **Edificio de boxes de una pieza** (`WeldPitBuilding`): los módulos horneados van rectos sobre una recta que no lo es del todo y dejaban rendijas. Al cargar, cada uno se dobla lo justo para que sus extremos coincidan con los de sus vecinos, todos pasan a ser una sola malla y una acera de hormigón tapa el césped al pie de las puertas. Los circuitos de `NewPitBuildings` (Melbourne) usan el modelo actual en vez del horneado.

## Vegetación

Árboles, arbustos, hierba, flores, palmeras, cactus y setos salen de `tools/blender/make_greenery.py` (con el módulo `bpy`) a `assets/props/greenery/`: 53 plantas, cada una con su versión ligera (`_low`), sin materiales, con el color en los vértices (alfa = cuánto se mueve con el viento).

Los circuitos horneados **no se rehacen**: llevan las plantas del kit y, al cargar, `Greenery.For` reconoce cada una por su número de caras y su tamaño y `TrackBuilder.Reinstance` pone la nueva, con el mismo pie, altura y anchura. Por eso los modelos originales deben seguir en el repo. Una planta nueva en un circuito necesita su línea en `Greenery.Kinds`; sin ella se ve la original.

- **Lo que crece solo** (`Wilds.cs`): al cargar un circuito horneado, un mapa de casillas de una unidad marca lo ocupado (pista, edificios, caminos, paddock, agua) y en lo libre se siembran hierba alta, flores, helechos, arbustos, troncos, rocas y más árboles, de las mismas especies que ya tiene el circuito; en el desierto, acacias, palmeras, agaves y buganvillas. Es siempre igual para cada circuito. Con gráficos en BAJA hay menos sotobosque. Modelos `wild_*` y `desert_*`.
- **Suelo a manchas:** `Greenery.PaintGround` pinta tonos de hierba o arena en los vértices del terreno.
- **Lejos:** los árboles pasan a la versión ligera a 42 unidades; arbustos y hierba dejan de dibujarse a 170 y 95.
- **Color:** un único shader da a cada planta su tono según su posición y un balanceo suave. `Greenery.Recolour` cambia el turquesa de las rocas, el verde grisáceo del suelo y la arena casi blanca de los kits.

## Rendimiento de los circuitos

- **Público por cuadros y con tres detalles** (`CrowdBuilder.Flush`): figura completa hasta 14 unidades del centro del cuadro, ligera (`_low`) hasta 32 y, más allá, `fan_far` (56 caras) para todas las poses.
- **Piezas fundidas** (`MeshFlattener`): los materiales lisos de un modelo pasan a una sola superficie, con el color en los vértices y el metal y la rugosidad en una carta de 16×16. Lo que lleva textura, brilla o es transparente queda aparte. Se aplica al cargar a los decorados horneados y a los coches; `Batch` junta además focos y postes.
- **Sombras solo de lo que cuenta:** no proyectan el suelo, la pista (salvo con tramos elevados), lo que mide menos de 0,8 unidades, los postes de los focos ni las piezas interiores del coche.
- **Lo pequeño no se dibuja a lo lejos** (`Reinstance.Thin`).

**Desenfoque del fondo** (`RaceCamera`, opción «Desenfoque» del menú de carrera; activado salvo en calidad baja, y se guarda la elección): el de Godot necesita leer la profundidad, que el renderizador móvil no da con MSAA, y emborronaba todo. En su lugar hay tres láminas a distintas distancias que repintan, cada vez más suave, solo lo que tienen detrás. No actúa en la vista de mapa.

Triángulos por fotograma, sombras incluidas (recta de boxes / media vuelta), en calidad alta de escritorio:

| Circuito | Antes | Ahora |
| --- | --- | --- |
| Yas Marina | 5,10 M / 3,62 M | 1,86 M / 0,99 M |
| Brasil | 3,24 M / 4,24 M | 1,47 M / 1,10 M |
| Baréin | 3,14 M / 2,73 M | 2,02 M / 1,80 M |
| Qiddiya | 3,65 M / 2,77 M | 1,96 M / 1,29 M |

## Público, mecánicos y comisarios (v29)

> **Estilo actual**: cuerpos redondeados, a juego con el coche (`tools/blender/figure.py`: extremidades, torso, cabeza, pelo, gorra, casco y auriculares, compartidos por `make_people.py`, `make_pitwall.py` y el casco del piloto). Los mecánicos (`crew_*`) llevan casco integral del equipo; en el paddock, el personal (`staff_*`) va con auriculares. El público lejano usa `fan_*_low` (unas 170 caras, `CrowdBuilder.NearRange`). Proporciones de un adulto de 1,78 m, unas siete cabezas (medidas en `figure.py`). El shader mueve piernas y brazos según UV.y (0,125 piernas, 0,875 brazos, 0,5 cuerpo). Los ingenieros del muro, horneados en cada circuito, se cambian al cargar por el modelo actual (`TrackBuilder.RefreshPitWallStands`).

Personas low-poly hechas en Blender con un script (`tools/blender/make_people.py`, se ejecuta con `blender --background --python make_people.py -- <carpeta>` o con el módulo `bpy`). Salen 5 modelos en `assets/people/` (~200 triángulos cada uno): `fan_standing`, `fan_cheering`, `fan_standing_wide`, `mechanic` (con los brazos hacia delante, como con la pistola de las ruedas) y `mechanic_standing`.

- Cada modelo es una sola malla y su UV.x marca la parte del cuerpo (camiseta/mono, piel, pantalón, pelo, zapatillas, gorra). Un shader (`CrowdBuilder`) pinta cada persona con colores distintos, así que con unos pocos `MultiMesh` hay miles de personas diferentes casi sin coste.
- **Gradas**: aficionados en las 7 filas de cada grada (~78 % de ocupación) con camisetas de los equipos; algunos celebran saltando.
- **Boxes**: 2–4 mecánicos con el mono del equipo en la puerta de cada garaje.
- **Comisarios**: con mono naranja cada cierto tramo, alternando lados y lejos de la pista y de los edificios.
- Sin sombras y ocultos a más de 260 unidades, para el móvil. Los modelos son originales (generados con el script), sin licencias de terceros.

## Energía y Overtake Mode (v28)

Como en el reglamento 2026: el DRS desaparece y llegan la batería y el **Overtake Mode** (`EnergyModel`).

- **Batería** (0–100 %, se sale al 80 %): se recarga en frenadas y curvas y se gasta en las rectas. El cálculo es por circuito (`EnergyModel.PhaseSeconds`), así que en todos el balance es el mismo.
- **Modos de energía** (botón en la tarjeta de cada piloto, toca para cambiar):
  - RECARGAR: −1 % en recta, +24 % de batería por vuelta.
  - EQUILIBRADO: neutro.
  - BOOST: +0,9 % en recta, −25 % de batería por vuelta.
  - Batería vacía: −1,8 % en recta (solo motor térmico). La torre lo marca con "BAT".
- **Overtake Mode** (sustituye al DRS, desde la vuelta 3): a menos de 1 s del coche de delante en el punto de detección de cada zona, ese coche tiene +2,5 % en la recta. Como en 2026, es energía extra aparte de la batería normal: no la gasta, así que atacar no deja al piloto sin batería para las vueltas siguientes, y funciona aunque la batería esté vacía. También vale contra un doblado. En la torre: "OVT".
- **IA**: recarga por debajo del 20 %, usa BOOST para atacar o defenderse si tiene más del 35 %, y vacía la batería en las últimas vueltas. En libres y clasificación: recarga en la vuelta de salida y BOOST en la lanzada (sale del garaje con la batería llena).
- Con bandera amarilla o safety car todos recargan.

## Banderas azules y DRS al doblar (v27)

- **Bandera azul**: cuando un coche con al menos una vuelta de ventaja llega a menos de 1,6 s por detrás en pista, el doblado no defiende, se aparta de la trazada hacia el lado contrario y levanta (−1,5 %, −5 % cuando lo tiene a menos de 0,7 s). En la torre sale "AZUL". En libres y clasificación pasa lo mismo con un coche en vuelta lanzada que alcanza a otro en vuelta de salida o de entrada.
- **Al doblar**: la detección (antes DRS, ahora Overtake Mode) usa también el coche que hay físicamente delante en pista, aunque vaya doblado, así que quien dobla la tiene si lo pilla a menos de 1 s.

## Aceleración progresiva (v26)

Los coches ya no pasan de 0 a 300 km/h de golpe: desde parado (parrilla, box, garaje) o al salir del limitador del pit lane aceleran con un límite de tracción (`CarSimulator.AccelerationLimit`): ~15 m/s² arrancando (0-100 km/h en ~2 s) que baja a ~2 m/s² cerca de la punta. Es algo más permisivo que el perfil de velocidad del circuito, así que en una vuelta normal no cambia nada.

## Salida con semáforo (v24)

La carrera arranca con los coches parados en la parrilla: se encienden los cinco pares de luces rojas, uno por segundo, y tras una espera aleatoria (0,6–3 s) se apagan y empieza la carrera. El semáforo se dibuja arriba en el centro del HUD (`StartLightsView`); en la simulación es `RaceEngine.StartLights` (0–5 luces, −1 = apagado).

## Reglaje en los libres (v22)

Como en Motorsport Manager: en el garaje se ajusta el coche y, tras cada tanda, el piloto cuenta cómo va.

- **Cinco ajustes** (0–100): alerón delantero, alerón trasero, suspensión, caída y desarrollo de la caja.
- **Ideal oculto por piloto y circuito**: los circuitos rápidos piden menos alerón, caja más larga y coche más rígido; cada piloto tiene además sus manías (unos ±10 puntos). Se calcula en `SetupModel.Ideal`.
- **Cada ajuste influye en varias áreas** (como en MM): Aerodinámica = alerones + algo de suspensión; Manejo = suspensión, caída y alerón delantero; Velocidad = caja, y el alerón trasero y la caída restan. Bajo cada área se indica qué ajustes la suben (▲) o bajan (▼).
- **Zona ideal en cada barra**: el piloto marca con dos rayas verdes dónde cree que está lo ideal de cada área. Siempre contiene el ideal real, pero al principio es ancha y descentrada; se estrecha con cada vuelta que da en la sesión. El marcador blanco indica dónde dejan el área los deslizadores actuales y se mueve en directo. La **marca gris** es tu mejor reglaje hasta ahora (el de mayor satisfacción); los deslizadores muestran también sus valores ("mejor reglaje: 46").
- **Comentarios del piloto por radio en cada vuelta**: nota de cada área (Malo / Regular / Bueno / Excelente) y una frase ("Le falta carga, el coche flota en las curvas rápidas"). A partir de 4 vueltas en la sesión dice también cuánto: un poco, bastante o mucho.
- **Satisfacción** (0–100 %) = media de las tres áreas. Afecta al ritmo ya en los libres y se arrastra a clasificación y carrera: 100 % = +1 %, 75 % = neutro, 50 % = −1 % (unos 2 s por vuelta entre un reglaje malo y uno perfecto).
- **Evolución de la pista**: en los libres la pista empieza verde (−0,8 %) y gana goma con las vueltas; en clasificación (poca gasolina, pista engomada) se va un +0,6 % más rápido en la Q1, +0,8 % en la Q2 y +1 % en la Q3.
- **Tus coches no salen solos**: se quedan en el garaje hasta que pulsas SALIR A PISTA (si usas SIMULAR SESIÓN, el equipo los saca con el plan de la IA).
- Los equipos llegan con un reglaje base de simulador. El ingeniero de la IA corrige tras cada tanda y acaba en un 85–95 %. Tus coches también los ajusta tu ingeniero hasta que tocas un deslizador; desde entonces el reglaje es solo tuyo.
- Los ajustes solo se cambian con el coche en el garaje. La pantalla de reglaje pausa la sesión mientras está abierta.
- UI: botón **REGLAJE** en la tarjeta de cada piloto durante los libres. La tarjeta muestra la última satisfacción conocida.

## Fin de semana: Libres, Clasificación y Carrera (v21)

Cada Gran Premio tiene ahora tres sesiones encadenadas:

| Sesión | Duración (tiempo simulado) | Qué pasa |
|---|---|---|
| Entrenamientos libres | 40 min | Los coches salen del garaje en tandas (medio, duro y blando) y se trabaja el **reglaje** (ver abajo). |
| Clasificación | Q1 9 min · Q2 8 min · Q3 7 min | Formato eliminatorio: caen 6 en la Q1, 6 en la Q2 y los 10 últimos pelean la pole. Una vuelta lanzada que empezó antes de la bandera a cuadros cuenta. |
| Carrera | 30 vueltas | Se sale en el orden de la clasificación. |

- Cronometraje: la vuelta se cierra en el instante exacto en que se cruza la línea (interpolado dentro del tick). Las vueltas de salida, de entrada o por el pit lane no cuentan.
- Torre: mejor vuelta del líder y diferencias, OUT / IN / BOX, zona de eliminación en rojo y los eliminados en gris.
- Tarjetas de tus pilotos: última y mejor vuelta (la mejor de la sesión sale en morado), estado de la vuelta, el neumático a montar (− / +), **SALIR A PISTA** y **VOLVER AL GARAJE**. Tus pilotos siguen el plan del equipo hasta que les das una orden.
- Al acabar cada parte sale un panel con la clasificación y el botón para seguir (EMPEZAR LA Q2, IR A LA CARRERA…).
- Menú: **SIMULAR SESIÓN** resuelve al instante lo que queda de sesión; **NUEVO GP** empieza otro fin de semana desde los libres.
- **Gasolina** (`FuelModel.cs`): sin repostaje, como en la F1 actual. Cada coche sale con la carga de su equipo: **justa** (96 % de lo que pide la carrera: más ligero, habrá que ahorrar), **normal** (+1,5 %) o **con margen** (+5 %); se elige en la pantalla de estrategia, con los kg y el consumo previsto (1,2 kg/vuelta en Mónaco, hasta 1,8 en los más rápidos, por la velocidad media del circuito). La IA elige la suya (la mayoría normal, algunos justa o con margen). El peso cuenta: ~0,03 % de vuelta por kg frente a la carga media de la carrera (así los tiempos de la carrera quedan donde estaban: se va más lento al principio y más rápido al final) y algo más de desgaste de neumáticos con el depósito lleno. Atacar gasta un 7 % más, cuidar un 5 % menos, el coche de seguridad un 45 % menos; **ahorrar** (levantar antes de frenar) gasta un 12 % menos y cuesta un 0,7 % de ritmo. En la tarjeta del piloto: kg que quedan, el margen en vueltas a la bandera y el botón AHORRAR (también en la tarjeta compacta del móvil); el ingeniero avisa por radio cuando no llega («AHORRA GASOLINA» / «SEGUIMOS») y cuando ya hay margen. La IA ahorra sola cuando le hace falta; los coches del jugador solo si él lo ordena (en una carrera simulada, su equipo). Sin gasolina, el coche se para en la pista. Solo en carrera: libres y clasificación van con poca gasolina. En directo: órdenes `fuel-load` y `fuel-save`.
- **Proveedor de combustible** (`FuelSuppliers.cs`, `LocalGameApi.Fuel.cs`, en Sede › Patrocinadores y avisado en la pretemporada): cuatro marcas inventadas, como mucho 3 equipos cada una, o el combustible estándar (nada a favor ni en contra). **Vortex Racing Fuels**: +1,2 puntos de punta y aceleración, +2 % de consumo, cuesta 180 k$ por GP. **Helion Energy**: +0,6 de punta y aceleración, −2 % de consumo, 60 k$ por GP. **Verda Sustainable** (100 % sostenible): −5 % de consumo y paga 220 k$ por GP. **Duratec Lubricants**: −30 % de averías de motor y caja de cambios y paga 90 k$ por GP. Cambiar es gratis hasta el primer GP de la temporada; después cuesta 400 k$. La IA firma al empezar la temporada (los de delante buscan potencia, los de atrás dinero o el combustible verde). La potencia entra en los puntos del coche (`WithConcept`), el consumo en la carrera (`RaceSimulationConfig.FuelEfficiency`: cargas más ligeras y menos ahorro), la fiabilidad en las averías de liga y el dinero en las finanzas de cada carrera. API: `GET/PUT /league-teams/{id}/{teamId}/fuel-supplier`.
- **Túnel de viento: horas y correlación** (`CarDevelopment.TunnelGrant/WithTunnel/Correlation`): como las restricciones de pruebas aerodinámicas de la F1, cada GP da horas según la posición en constructores (8 h de base: el líder un 70 %, el último un 115 %; sin carreras, el 100 %), hasta un máximo de 40 en la cuenta; cada temporada empieza con al menos 16. Solo los alerones pasan por el túnel: en la Fábrica se eligen 0–30 horas (de 5 en 5) y validan el diseño antes de construirlo: sube el mínimo de la mejora prevista (hasta la mitad del rango con 30 h), baja la probabilidad de que salga peor (hasta un 60 %) y sube algo la de que salga mejor; la instalación del túnel hace que cada hora rinda más (nivel 1: 90 %, nivel 5: 130 %). Cuando la pieza sale de fábrica, el mensaje del departamento de diseño cuenta la **correlación túnel–pista**: si ha salido por encima, dentro, en lo más alto o bajo, o por debajo de lo previsto, y con cuántas horas. La IA mete hasta 20 h en sus alerones.
- **Pantallas de revelado** (`Screens.Reveal.cs`, `RevealGlow`): dos momentos tienen su propia pantalla completa animada (fondo oscuro, líneas de velocidad, halo del color del momento). **Pieza nueva de fábrica**: el mensaje "Pieza lista" lleva `PartReveal`; al entrar en la liga sale la pieza (su imagen escalando), el contador de la mejora, dónde cayó dentro del rango previsto, el veredicto (correlación túnel–pista en alerones) y los botones MONTAR EN EL COCHE / SEGUIR. Se marca como vista en este dispositivo (`ui_prefs.cfg`, sección `reveals`) solo al cerrarla. **Contrato de combustible**: al firmar un proveedor en Sede › Patrocinios, barrido con la marca y su color, efectos uno a uno y CONTINUAR.
- **Carrera simulada = calculada** (`RaceEngine.SimulateCalculated`, `RaceEngine.Calculated.cs`): no corre la carrera por detrás, la resuelve vuelta a vuelta con los mismos modelos. Tiempo de cada vuelta: ritmo base (coche, piloto, reglaje), neumáticos (`TyreModel`: compuesto, desgaste y temperatura, en 6 pasos por vuelta), agua en pista (el clima de la sesión avanza vuelta a vuelta: chubascos, secado, el compuesto que pide), modo del piloto, química con el ingeniero, salida parada y un poco de ruido según la constancia. Los pilotos deciden como en pista (los mismos controladores); los coches del jugador siguen su plan y el equipo los llama a boxes si cambia el tiempo. Paradas: pit lane + tiempo parado del equipo, con los juegos del fin de semana. Adelantar exige ventaja de ritmo (más en un circuito urbano); doblar a rezagados cuesta algo. Errores y accidentes más probables con lluvia, con el neumático equivocado y atacando; un accidente saca el coche de seguridad (el grupo se agrupa, parar sale barato); las averías de liga llegan a su distancia. La bandera: el líder tras la última vuelta y cada uno en su siguiente paso por meta (quien va a más de una vuelta queda doblado). Comparado con la carrera completa en Barcelona, Mónaco y Spa (seco y con lluvia): mismos doblados, paradas y distancias parecidas, en ~1 ms en lugar de ~800 ms. Mientras, un panel reproduce las vueltas en 2–4 s (barra de progreso, vuelta, clima, los tres primeros y tus coches, lo último que ha pasado) y el resultado se muestra al acabar (`RaceHud.Simulation.cs`). Libres y clasificación siguen avanzando su reloj rápido, con el panel de «simulando» delante.
- Al acabar, las diferencias de los coches en la misma vuelta son tiempos reales de llegada (antes salía la distancia: +92.000) y los doblados muestran «+N V».
- Código: `SessionDirector` (simulación, sin Godot) lleva el reloj, los planes de la IA, el cronometraje y las eliminaciones; `RaceEngine` lo usa cuando `RaceSimulationConfig.Session` no es `Race`.

## Equipos reales de F1 y colores F1 (v20)

- **Las 11 escuderías de 2026 (22 coches)** con sus colores de retransmisión: Mercedes, McLaren, Red Bull, Ferrari, Williams, Aston Martin, Racing Bulls, Alpine, Haas, Audi y Cadillac. El rendimiento de cada coche es solo para equilibrar el juego.
- **Paquete de arte** `assets/others/yvuiwcbjkczvamggskvt/`:
  - Logos: `teams/{assetId}`.
  - Retratos: `drivers/{rosterId}/{rosterId}_{assetId}.png`, el piloto con el mono de cada equipo. Si no está, se usa `_default`, después el piloto anónimo con el mono del equipo (`drivers/default/default_{assetId}.png`) y por último `assets/drivers/`.
  - Cada piloto sale con el mono del equipo en el que corre.
- **HUD con la paleta de F1**: paneles negro carbono (#15151E), acento rojo F1 (#E10600) y texto blanco. Las filas de tu equipo se tiñen con el color de tu escudería, y las tarjetas muestran el logo del equipo.
- Los pilotos generados de relleno ya no repiten el apellido de un piloto real.

## HUD estilo Motorsport Manager Mobile (v19)

- **Torre de tiempos a la izquierda:**
  - Arriba, una cabecera «CARRERA · Vuelta x/30»; tócala para alternar entre intervalo y diferencia al líder.
  - En cada fila: posición, barra con el color del equipo, apellido, diferencia, compuesto y PIT, DRS u OUT.
  - Tu equipo aparece resaltado y el coche que sigues, en blanco.
- **Dos tarjetas de muro de boxes a la derecha**, una por cada piloto tuyo:
  - Foto (o iniciales), posición, apellido y vuelta. Toca la cabecera para seguir a ese piloto.
  - Sección ESTRATEGIA: neumático (compuesto, temperatura y vida, con aviso FRÍO o CALIENTE), DELANTE, DETRÁS, MODO con tres puntos y botones − / +, y LLAMAR A BOX.
- **Barra inferior**, con iconos dibujados por código:
  - Menú: cambiar de circuito, desenfoque y nueva carrera.
  - Cámara: cambia de cámara y unos puntos indican cuál está activa.
  - Pausa y reanudar.
  - Vuelta y progreso de la carrera.
  - Velocidad: cambia de velocidad y unos puntos indican cuál está activa.
- **Mensajes de dirección de carrera y avisos** (adelantamientos y paradas) arriba en el centro.
- **Fotos de pilotos:** van en `assets/drivers/` (ver `assets/drivers/LEEME.md`).

## Cámara onboard (v18)

- **Cámara ONBOARD** (también al recorrer las cámaras con el ciclo): la vista desde el airbox, encima del casco del piloto, mirando hacia el morro.
  - La posición va fija al coche. La dirección de la vista está ligeramente amortiguada para que no tiemble.
  - Arrastrando con el dedo se mira a los lados.
  - Lente angular de 78°, para que se vea el halo y el morro.
  - La niebla empieza a 45 m y es total a 170 m.
- **Línea de salida:** se ha quitado el pórtico que añadí en la v15. La pieza `roadStart` del kit ya lleva su propio arco, así que había dos.

## Pilotos reales desde un roster (v16)

- **Roster:** `data/drivers.json` admite la respuesta de lista del backend (`{ isSuccess, value: [...] }`), un array, o fichas de piloto pegadas una detrás de otra. Los stats pueden venir en `stats` o en `baseStats`. Si falta `overall`, se calcula con una media ponderada de los stats (el ritmo pesa más). `identity.dorsalNumber` es el número del coche; quien no lo tenga recibe el número libre más bajo. Si un piloto aparece repetido, cuenta una sola vez. Si existe, `RaceController` lo carga al arrancar (`DriverRoster.Parse` y luego `Drivers.UseRoster`). Si no, se usa la parrilla generada.
- **Selección:** se cogen los 20 mejores por *overall* (los empates se resuelven por nombre, así que es determinista). Se reparten de mejor a peor en los equipos ordenados por rendimiento de coche: los dos mejores al mejor coche, y el mejor de cada pareja en el asiento 1. Si hay menos de 20, se completan con pilotos generados con valoraciones por debajo de los reales.
- **Conversión de stats** (escala del roster, unos 70–97, a la de la simulación, donde 50 es la media): `50 + (stat − 85) × 2,5`.
  - **Ritmo:** cada punto vale ±0,4 % de ritmo por vuelta (94 → +3,6 %).
  - **Pilotaje:** media de racecraft y overtaking.
  - **Regularidad:** media de consistency y composure.
  - **Agresividad:** sale de overtaking, defending y composure.
  - **Salidas:** starts da ventaja o la quita en los primeros 8 s de carrera.
  - Feedback: en los libres la zona verde del reglaje es más estrecha (0,7x el ancho con el mejor, 1,3x con el peor) y el ingeniero de la IA acierta antes. Experiencia: menos errores y salidas de pista (0,8x–1,2x; el doble de diferencia en las tres primeras vueltas). Adaptabilidad: con la pista mojada, menos errores (0,7x–1,3x) y hasta ±1 % de ritmo.
- **Códigos de TV** únicos: si dos pilotos coinciden (Perez y Pereira), el mejor valorado se queda el código normal.
- **Salida de pista** de la vuelta 2: el coche se elige al azar, ponderado por el riesgo de cada piloto (que viene de su composure).
- **Clasificación final (corrección):** el líder termina al acabar la última vuelta y los demás en su siguiente paso por meta, sin vueltas extra para los doblados. El orden de llegada es el de paso por meta. Antes, a 8x, se ordenaba por cuánto se había pasado cada coche de la línea en el último paso.

## Bahréin de noche (v15)

Inspirado en «F1 Bahrain lowpoly circuit» de rickythunder (Sketchfab). Ese modelo no se puede usar directamente: es de pago y tiene 1,4 millones de triángulos. Se ha rehecho solo con piezas de Kenney.

- **Gradas según el plano real:**
  - Main (incluye Batelco) y Turn 1 frente a boxes.
  - University 1, 2 y 3 en el exterior de la T1-T3.
  - Victory 1 y 2 en la recta de atrás, por fuera de las últimas curvas.
- **Torre de Sakhir:** la torre redonda VIP detrás del paddock. Está hecha con dos torres del kit de ciudad giradas 45° entre sí, lo que da un fuste casi redondo, y una corona más ancha encima.
- **Noche:**
  - Mástiles `lightPostLarge` cada 26 m alrededor de la vuelta, alternando lados y más allá de las escapatorias, con los focos emisivos.
  - Brillo (glow) activado en los circuitos nocturnos.
- **Desierto:**
  - Dunas suaves que se levantan a partir de unos 35 m de la pista.
  - Vegetación escasa: palmeras cerca del circuito, cactus y matorral, y rocas altas sobre las dunas.

En todos los circuitos:

- **Paddock** detrás de los garajes: oficinas de equipo (algunas con planta superior) y, detrás, carpas y equipos de radar.
- **Pórtico de salida** con los semáforos en la línea de meta y bandera a cuadros.
- **Vallas publicitarias** a lo largo de las rectas de DRS.

## Niebla más densa (v14)

- **Niebla más densa en todos los circuitos:**
  - Cámaras COCHE y TV: empieza 30 m detrás del coche seguido y es total a 130 m.
  - MAPA: despejada sobre el circuito y total a 70 m de su borde. El terreno sigue otros 160 m más allá.
  - La curva de la niebla es lineal y afecta al cielo al 100 %.
- **Horizonte sin cortes:** por debajo del horizonte, el cielo tiene el mismo color que la niebla, y hay un plano enorme de ese color bajo el terreno. Más allá del borde del mundo solo se ve niebla, nunca un hueco.

## Fluidez (v13)

- **Simulación a 30 Hz** (antes 10 Hz). A 1x los coches van 3 veces más rápido que su ritmo real (los circuitos 3D están dibujados más pequeños que reales frente al coche, y así se ven bien); el reloj de las sesiones se muestra en segundos reales y los tiempos por vuelta y diferencias en tiempo de carrera. Se acelera a x2, x4, x8 o x16. «Simular sesión» avanza 0,8 s por tick. Las ventanas de detección (DRS, entrada a boxes) se adaptan al tamaño del paso, así que a x16 no se saltan.
- **Interpolación cúbica monótona** (Hermite / Catmull-Rom con el límite de Fritsch-Carlson) de la distancia y del carril:
  - La vista va una instantánea por detrás (33 ms) para tener un punto a cada lado de la curva.
  - Así la velocidad no da saltos en cada paso y la curva nunca se pasa de largo.
- **Cambio de carril con muelle críticamente amortiguado**: los cambios de carril de la simulación, que van a velocidad constante, se ven como curvas en S. El muelle tiene en cuenta la velocidad lateral, así que no se retrasa respecto a la trazada.
- **Orientación según el movimiento real**: dirección de la pista más el ángulo de deriva (`atan2(lateral, avance)`), con suavizado exponencial.
- **Cámara con suavizado exponencial**, que se comporta igual a 30, 60 o 120 fps. La dirección de la cámara de persecución también se suaviza.
- **Prueba sin pantalla** (60 fps, Barcelona): la irregularidad de la velocidad pasa de alrededor de 2,25 a 0,011, y la de la velocidad lateral de alrededor de 2,4 a 0,033.

## Coche F1 (v12)

- **Modelo:** `assets/others/car/f1_hd.glb`, hecho desde cero en Blender (`tools/blender/make_car_hd.py`) con las medidas del anterior; si falta, vuelve al `race.glb` de Kenney. El anterior (`f1.glb`, salasilma13, CC BY 4.0) se conserva sin usar.
- **Colores:** la carrocería principal va con el color del equipo, el segundo color en un tono más oscuro y los detalles en blanco. Los materiales se duplican por coche.
- **Neumáticos:** la franja del flanco cambia de color según el compuesto: blando rojo, medio amarillo y duro blanco.
- **Tamaño y ruedas:** se escala a 2,3 m de largo, la huella que usa el modelo de tráfico, y las ruedas giran según la distancia recorrida.

### Créditos

- «Low Poly-F1» de **salasilma13** (https://sketchfab.com/3d-models/low-poly-f1-0ac02bfa81f64549be15acaa78f36f29), licencia **CC BY 4.0**. Hay que acreditar al autor en el juego publicado (pantalla de créditos o ficha de la tienda).
- Kenney: kits Racing, Car, Nature y City (CC0).

## Gradas (v10)

- **Montmeló según su plano de tribunas** (`TrackBuilder.RealStands`):
  - Principal (cubierta) y J frente a boxes.
  - K, E, F y A en la T1-T2.
  - L y M en el interior (T3-T5).
  - S y N a la salida de la T8-T9.
  - El «estadio» B, G y C en la T10-T13, con G como la más grande.
  - H en la última curva.
  - Las tribunas se colocan en bloques continuos, por fracción de vuelta, en el lado que toca (exterior o interior de la curva, o frente a boxes). Usan la grada abierta, la cubierta o la de toldo del kit.
  - Los demás circuitos siguen una regla genérica: recta principal más curvas lentas.
- **Terreno bajo los edificios** (`BuildFoundations`):
  - Cada garaje y cada edificio se asienta sobre una plataforma con el material de hierba del kit. Las gradas modulares no: llevan su propia base (ver *Gradas con base propia*).
  - El borde baja suavemente hasta el terreno, así que nada flota.
  - Los árboles y rocas evitan esas zonas.

## Rendimiento, neumáticos y muro de boxes (v9)

Ideas tomadas de StintegyEVO (AGPL-3.0). Solo se han tomado las ideas; no se ha copiado código.

- **Pilotos con atributos de 0 a 100** (`DriverAbilities`):
  - Ritmo, Frenada (gana tiempo en las zonas de frenada), Pilotaje (remata un adelantamiento cuando va a la par), Defensa y Agresividad (probabilidad de cubrir un ataque), Regularidad (menos ruido vuelta a vuelta) y Gestión de neumáticos (menos desgaste).
  - Los equipos tienen un rendimiento de coche ligeramente distinto.
- **Neumáticos** (`TyreModel`):
  - Compuestos blando, medio y duro, cada uno con su agarre, su ventana de temperatura de ±12 °C y su duración.
  - La duración se expresa como parte de la carrera, así que cualquier distancia pide al menos una parada.
  - La temperatura sube atacando o en aire sucio y baja conservando o tras el safety car.
  - Fuera de la ventana se pierde agarre. A partir de un 72 % de desgaste empieza el «acantilado».
  - Los neumáticos salen fríos de boxes, así que la vuelta de salida es más lenta y hay *undercut* y *overcut*.
- **Aerodinámica del coche de delante**:
  - Aire sucio en curva a menos de 1,2 s: hasta −2,2 % de ritmo y neumáticos más calientes.
  - Rebufo en recta a menos de 1 s: hasta +1,8 %.
  - DRS: zonas calculadas en las rectas más largas, detección a menos de 1 s al entrar en la zona, +3,2 %. Se activa desde la vuelta 3, nunca con safety car.
- **Agarre combinado** en el perfil de velocidad: el agarre se reparte entre girar y frenar o acelerar. Con el coche ya girando se frena menos (*trail braking*) y la potencia entra al ir enderezando.
- **Pilotos enchufables** (`IDriverController`):
  - `AiDriverController` elige el modo (CONSERVAR, NORMAL o ATACAR) según los huecos, la temperatura y el desgaste.
  - Decide cuándo parar: por desgaste, aprovechando el safety car o por la parada obligatoria con dos compuestos. Cerca del final no para si los neumáticos aguantan.
  - `PlayerDriverController` recibe las órdenes del muro de boxes. Sin órdenes, sigue el plan por defecto.
- **Interfaz**:
  - Letra y color del compuesto en la torre, y DRS en verde.
  - La tarjeta del piloto muestra compuesto, temperatura, vida restante, modo y si el neumático está frío o caliente.
  - Botones CONSERVAR / NORMAL / ATACAR / BOX cuando sigues a un coche de tu equipo.
  - Avisos de cada parada.

## Trazada ideal, adelantamientos y defensa (v8)

- **Trazada ideal**:
  - `TrafficModel.ComputeRacingLine` busca para cada circuito el recorrido que pide menos fuerza lateral, con más peso a la salida de la curva que a la entrada (`ExitPriority`): el coche gira más al principio, pisa un vértice algo tardío y deja que la fuerza lo lleve hasta el borde exterior mientras acelera.
  - En la trazada, el coche llega con las ruedas hasta la línea blanca (`WheelTrack`); los carriles de adelantar y defender siguen siendo más estrechos.
  - `CarView` sigue el carril de la simulación sin retraso: antes iba ~0,14 s por detrás de la trazada.
  - Respeta el ancho útil de la pista y da la trazada clásica de fuera, dentro y fuera.
  - Cuando nadie se lo impide, los coches siguen esa línea mirando un poco por delante.
- **Adelantamiento**:
  - Cuando un coche queda bloqueado, sale por un lado del de delante. Prefiere el interior de la próxima curva y, si no, el lado que le pide menos movimiento.
  - Si le cierran la puerta, prueba una vez por el otro lado.
  - Al terminar, vuelve a la trazada.
- **Defensa**:
  - Con un atacante todavía detrás (sin llegar a estar a su altura), el defensor decide una vez por atacante y vuelta si cubre el lado que este busca.
  - La decisión es determinista, con un 45 % de probabilidad, para que las repeticiones salgan iguales.
  - Solo puede hacer un movimiento: si el atacante cambia de lado, no vuelve a moverse.
- **Respeto**:
  - Nadie gira hacia un coche que tenga a su lado; siempre le deja el ancho de un coche.
  - Las reglas de hueco mínimo siguen evitando cualquier solape.

## Niebla

Niebla de profundidad del color del horizonte. Empieza justo después del circuito según la cámara: detrás del coche seguido en COCHE y TV, y pasado el borde del circuito en el MAPA. El terreno se extiende 160 m más allá de la pista, así que lo que se ve a lo lejos se funde con la niebla en vez de acabar en un borde.

## Pista y coches: todo con piezas de Kenney

Lo único que viene del proyecto web es la **forma** de cada circuito, es decir, su trazado real sacado del SVG. Todo lo que se ve son piezas de los kits, dobladas sobre ese trazado:

| Elemento | Pieza |
|---|---|
| Asfalto | `roadStraight`, una pieza por tramo del trazado |
| Pianos | `roadCornerLargeBorder` (exterior) y `roadCornerLargeBorderInner` (interior): su arco de 90° se reasigna en coordenadas polares a cada curva real |
| Grava | `roadCornerLargeSand`, en las curvas con escapatoria |
| Salida y parrilla | `roadStart` (con su pórtico) y `roadStartPositions` |
| Pit lane | `roadPitStraight`, y `roadPitGarage` frente a los boxes |
| Barreras (y muro de boxes de reserva) | `barrierWall`, `barrierRed` y `barrierWhite` |
| Terreno | baldosa `grass` del kit sobre el relieve (con el material de arena en el desierto) |
| Garajes, gradas y vegetación | `pitsGarage`, `grandStand`, Nature Kit y City Kit |
| Coches | `race.glb` del Car Kit, con la pintura recoloreada por equipo mediante un shader |

En el interior de las curvas el ancho se limita al radio de giro, así que nada se pliega en las horquillas. Donde dos partes del circuito se acercan, los arcenes y la grava se recortan.

La línea de salida se adelanta automáticamente por la recta cuando el trazado original la pone justo después de una curva. Así la parrilla cabe entera en la recta, como en los circuitos reales.

**Falta en los kits:** no hay ninguna pieza con la línea de meta a cuadros pintada en el asfalto. La salida se marca con el pórtico de `roadStart`.

## Duelos: presión y errores (`BattleModel`)

- El coche que va a menos de 1 s detrás mete **presión** al de delante (más cuanto más cerca y cuanto mejor Racecraft/Agresividad). En cada frenada fuerte, el presionado puede cometer un error; su Consistencia lo reduce.
- Atacar también tiene riesgo: pegado a un buen defensor (más si cierra la trazada o si ya está por el interior), el atacante puede fallar; su Frenada y Consistencia lo reducen.
- Errores: **bloqueo** (~0,3 s, humo blanco en las ruedas delanteras, marcas de neumático y algo de desgaste), **trazada abierta** (~0,45 s, el coche se abre hasta el piano) y **salida de pista** (~1,1 s, por fuera del piano con polvo). Unos 10 por carrera de 30 vueltas.
- Las tiradas son un hash de coche, vuelta y curva: la carrera sigue siendo determinista para una semilla.
- Las marcas de goma (`SkidMarks`) se quedan en la pista y se desvanecen en un par de minutos.

## Velocidad: frenadas reales

`TrackGeometry.ComputeSpeedProfile` calcula, para cada punto de la vuelta, la velocidad a la que se puede pasar según el radio de la trazada ideal (`TrackDefinition.RacingLine`), no el del centro de la pista, con un agarre que aumenta con la carga aerodinámica. Después hace una pasada hacia atrás para las frenadas (unos 4,5 g) y otra hacia delante para la aceleración limitada por la tracción. En Barcelona salen 331 km/h al final de la recta, 139 en la T1, 95 en Seat y 87 en La Caixa. El agarre está ajustado para que la velocidad media del calendario siga en unos 230 km/h, porque de ella dependen el combustible, los reglajes y el peso de cada estadística. La velocidad que muestra el HUD es la de ese perfil, escalada por lo que el coche avanza de verdad: ritmo del piloto, safety car, tráfico o limitador del pit lane.

## HUD y cámara

- **HUD de retransmisión**: torre de tiempos inspirada en la F1 TV, ficha del piloto seguido al estilo Motorsport Manager, banner de dirección de carrera, avisos de adelantamiento y controles segmentados. Usa la tipografía Titillium Web (licencia OFL, en `assets/fonts`). No incluye logos ni tipografías oficiales.
- **Profundidad de campo**: viene desactivada, porque en el renderizador Mobile deja halos y dobles alrededor de los coches. Se activa con el botón **DESENFOQUE** del HUD. Cuando está activa, enfoca el coche seguido en las cámaras COCHE y TV, y da un efecto de maqueta en el MAPA.

## Qiddiya Speed Park Track (`qiddiya-circuit`)

GP de Arabia Saudí (19 de abril, tras Baréin). El circuito real está en obras, así que el trazado, la longitud y la numeración pueden cambiar:

- **Trazado** (`tools/qiddiya/make_qiddiya.py`): el del Gran Premio tal como está cartografiado en las obras, © OpenStreetMap contributors ([ODbL 1.0](https://opendatacommons.org/licenses/odbl/1-0/)). 7.222 m, 43 vueltas, antihorario, 21 curvas. Puntos de referencia en `QiddiyaLandmarks`.
- **Altimetría**: terreno de SRTM (NASA, dominio público, anterior a las obras), con unos 30 m entre el pie de The Blade y la curva 9, más los 70 m publicados de The Blade en la curva 1.
- **The Blade** (`TrackLayout.Aloft`, `TrackBuilder.AddBlade`): el tramo entre `BladeStart` y `BladeEnd` va en el aire, sobre pilares. El terreno no sube con la pista, y ahí no hay taludes, escapatorias, comisarios ni focos de suelo. Los dos brazos tienen la misma altura a la misma distancia de la horquilla, por eso comparten tablero cerca de la punta. La cinta de luz (`BladeLights`) y el tren de la montaña rusa (`CoasterTrain`) se crean en la carrera, no se hornean.
- **Escenario** (`TrackBuilder.Qiddiya.cs`, modelos propios en `assets/props/qiddiya`, generados con `tools/blender/make_qiddiya.py`): boxes por fuera de la recta, la plaza bajo The Blade (anillos de neón, escenario, público) rodeada de seis centros comerciales de cubierta bronce y fachada dorada, terraza con palmeras y espectadores en lo alto, piscina con fondo de cristal sobre la pista entre las curvas 10 y 11, montaña rusa junto a la recta de atrás, torres en el tramo urbano y los acantilados de Tuwaiq (`TrackLayout.Escarpment`).
- El protocolo online sube a 6: las apps anteriores no tienen este circuito y tienen que actualizarse. Las ligas ya creadas conservan su calendario.

## Ruedas de los coches (`WheelRig`)

Solo visual, para los F1 y el coche de seguridad:

- **Dirección**: las delanteras giran según la curva que traza el coche (la de la pista más su propio cambio de carril) y la batalla, un 25 % exagerado para que se vea (`Emphasis`) y con un tope de 24° (`FullLock`). En un trompo contravolantean.
- **Rodadura**: avanza con la distancia recorrida, con un tope por fotograma (`MaxStep`): a velocidad real cada fotograma daba casi un cuarto de vuelta y parecían quietas. En un bloqueo de frenos las delanteras se paran.
- En pausa se quedan como están. El coche de seguridad lleva las ruedas en nodos aparte (`Wheel_FL`…, `Model.part` en `tools/blender/make_vehicles.py`).

## Sombra de los vehículos (`CarShadow`)

Cada vehículo lleva en el suelo un rectángulo (2 triángulos, sin texturas) cuyo shader dibuja lo que el mapa de sombras del sol no resuelve a este tamaño: una penumbra suave bajo el cuerpo y el contacto de cada neumático.

- **Calidad media y alta**: la sombra que proyecta el coche sigue siendo la del mapa de sombras; `CarShadow` añade el contacto. **Calidad baja**, o más allá del alcance del mapa: el mismo rectángulo dibuja también la sombra proyectada, hacia donde va la luz (`SetLight`, cada fotograma: atardecer y lluvia incluidos).
- Solo lee dónde está el coche. Se apoya en el plano de la pista (pendiente y peralte), no en la carrocería: los gatos y los golpes no la levantan. En los gatos o sin ruedas desaparece el contacto, y sin alerón delantero, su sombra.
- Lo llevan los F1, el coche de seguridad, los camiones del paddock y los vehículos de la sede y del garaje. Para otro modelo: `CarShadow.Under(nodo, clave)` mide su huella.
- Las tapas de las ruedas proyectan por las dos caras: con una sola, la sombra era un anillo.
- No bajar el `ShadowBias` del sol para acercar las sombras a los neumáticos: salen bandas en los muros.

## Suzuka (`suzuka-circuit`)

GP de Japón (29 de marzo, entre Melbourne y Baréin). Trazado real (`tools/suzuka/make_suzuka.py`, a partir del GeoJSON de [f1-circuits](https://github.com/bacinger/f1-circuits), MIT):

- **Trazado**: 5.807 m, 53 vueltas y 18 curvas, pista de 44 unidades. Puntos de referencia en `SuzukaLandmarks`. Dos zonas están algo separadas de lo real porque la pista del juego es más ancha que su escala (`MOVES`): las eses, hasta 50 m, para que quepa el paddock, y la 200R y la recta de atrás, 26 m cada una.
- **Altimetría**: 40 m entre la segunda curva (lo más bajo) y Spoon (lo más alto). Cotas del láser de 5 m del instituto geográfico japonés ([GSI](https://maps.gsi.go.jp/development/elevation_s.html)) en los puntos marcados con `True` en `HEIGHTS`; el resto está interpolado.
- **El ocho**: la recta de atrás pasa por encima de la salida de Degner. Los coches son mucho mayores que la escala del circuito, así que el puente sube y el paso inferior baja más que en la realidad (`BridgeRise` y `UnderpassDip` en `TrackElevation`): quedan 5 unidades entre las dos pistas.
  - `TrackLayout.OtherLevel` dice si dos puntos están a distinto nivel: barreras, taludes y arcenes de uno no cuentan para el otro.
  - El puente y sus accesos son un tramo `Aloft`: el terreno es el de la pista de abajo y el tablero, los muros y los estribos los hace `TrackBuilder.AddFlyover`.
- **Escenario** (`TrackBuilder.Suzuka.cs`, modelos propios en `assets/props/suzuka`, generados con `tools/blender/make_suzuka.py`): edificio de boxes con terraza y torre de control, cerezos en flor en la parte este y cedros y alcanforeros al oeste, y la noria detrás de la tribuna principal (`FerrisWheel`, que gira en la carrera y no se hornea).
- **Paddock** (`EssesSite`): una fila de motorhomes entre los boxes y las eses; televisión, centro médico y helipuerto, en un recinto al otro lado de la pista.
- `--check-baked=suzuka-circuit` avisa siempre de `PuenteSuzuka`: compara con la caja del puente entero, igual que con The Blade.
- El protocolo online sube a 11: las apps anteriores no tienen este circuito y tienen que actualizarse. Las ligas ya creadas conservan su calendario; las nuevas tienen 13 carreras si no se elige otra cosa.

## Autodromo Nazionale Monza (`monza-circuit`)

GP de Italia, en el lugar de Mónaco. Trazado real (`tools/monza/make_monza.py`, a partir del GeoJSON de [f1-circuits](https://github.com/bacinger/f1-circuits), MIT):

- **Trazado**: 5.793 m y 53 vueltas, pista de 46 unidades (dos coches en paralelo caben de sobra). Las dos primeras chicanes están algo abiertas para que se lean a esta escala. Puntos de referencia en `MonzaLandmarks`.
- **Altimetría**: casi llano, unos 13 m: sube por la Curva Grande hasta las Lesmo (lo más alto), baja al Serraglio y termina en la Parabólica (lo más bajo).
- **Escenario** (`TrackBuilder.Monza.cs`, modelos en `assets/props/monza`, generados con `tools/blender/make_monza.py`): edificio de boxes de dos plantas en el interior, con cubierta blanca, podio redondo sobre el pit lane; la **Sopraelevata**, el peralte de hormigón de 1955, que cruza por encima de la pista en el Serraglio; el parque con robles, tilos y carpes, y cascinas lombardas. El puente cuenta como techo, no como pared: no aparta las cámaras.
- **Paddock** (`StripSite`): el interior es una franja entre los boxes y la recta de Ascari a la Parabólica, así que todo va en una sola fila detrás de los camiones.
- **Ligas guardadas con Mónaco**: al cargar, las rondas sin correr pasan a Monza en la misma fecha; las corridas conservan su nombre y sus resultados (`LocalGameApi.ReplaceWithdrawnCircuits`, `LeagueCalendar.Current`). El protocolo online sube a 5: las apps anteriores no tienen Monza y tienen que actualizarse.

## Circuit de Monaco (`monaco-circuit`, retirado)

**Fuera del calendario**: la pista es estrecha para dos coches en paralelo y los edificios tapan las cámaras. Se guarda por si se retoma: `.blend` y trazado en `tools/blender/tracks/archivo/monaco/`, escena horneada en `assets/tracks/archivo/`, y el código (`TrackBuilder.Monaco.cs`, `MonacoLandmarks.cs`), los modelos y `tools/monaco` siguen en su sitio. Lo que sigue describe cómo estaba.

Trazado real generado desde cero (`tools/monaco/make_monaco.py`):

- **Trazado**: línea central real de 3,337 km (GeoJSON de [bacinger/f1-circuits](https://github.com/bacinger/f1-circuits), MIT, trazado de OpenStreetMap), sentido horario, 720 muestras a 2,2 unidades/m. Las dos rectas de la horquilla del Grand Hotel (Mirabeau Haute → horquilla → Mirabeau Bas) se separan unos metros porque nuestra calzada es más ancha que la real respecto a los coches.
- **Altimetría real**: puerto ~2 m, Sainte Dévote 6 m, subida de Beau Rivage, Massenet 42 m, Casino 46 m (punto más alto), bajada por Mirabeau y la horquilla hasta Portier, túnel, chicane, Tabac y piscina (punto más bajo). Puntos de referencia en `MonacoLandmarks`.
- **Circuito urbano** (`TrackBuilder.IsStreet`): aceras en lugar de hierba, escapatorias de asfalto, guardarraíles con bandas publicitarias y valla anti-escombros pegados a la calzada, curvas más cerradas (radio mínimo 28), velocidades con los radios reales (horquilla ~70 km/h).
- **Escenario** (`TrackBuilder.Monaco.cs`, modelos en `assets/props/monaco`, generados con `tools/blender/make_monaco.py`): puerto y mar con agua animada y muelle de piedra, superyates amarrados de popa y fondeados, túnel con luces bajo el hotel del paseo marítimo, Casino de Monte-Carlo y Hôtel de Paris en la plaza, piscina Rainier III, palmeras en muelles y bulevares, edificios belle époque y torres llenando la ladera, y las montañas detrás.
- **Sin solapes**: cada modelo ocupa un rectángulo girado en el suelo (también las gradas, boxes y vallas publicitarias del circuito) y solo se coloca donde no pisa ninguno, ni la calzada, ni el agua (test de ejes separados).
- **Rendimiento**: solo la primera fila de edificios proyecta sombra (las filas de detrás, el relleno de la ciudad, yates y palmeras no), lo que reduce los triángulos por fotograma a la mitad (~0,5-0,6 M en onboard).
- Gradas reales: T/X en el Boulevard Albert 1er, A en Sainte Dévote, B en el Casino y N/O/P en la piscina. Pit lane a lo largo de la recta y zona de adelantamiento en la recta de meta.
- **Muros de contención**: el suelo sube hasta justo debajo de cada calle y cae con pendiente de muro (no de talud). Donde aun así queda por debajo de la calzada, un muro de piedra baja desde detrás del guardarraíl con acera encima, así que Beau Rivage y Mirabeau ya no flotan. En los tramos de entrada y salida de boxes, el guardarraíl va por fuera del pit lane y los edificios se apartan de él.
- **Edificios con más detalle y variedad** (`tools/blender/make_monaco.py`): nueve bloques belle époque (crema, salmón, ocre, blanco, rosa, amarillo, melocotón, uno estrecho y otro de piedra) con marcos de piedra en las ventanas, impostas en cada planta, planta baja almohadillada, pilastras en las esquinas, balcones en todas las plantas o en plantas alternas, chimeneas o azoteas con depósito. La tercera fila y el relleno de la ladera usan su versión `_far` (paredes, tejado y ventanas, una quinta parte de triángulos), así que el escenario tiene un 25 % menos de triángulos que antes con más detalle en primera fila.
- **Borde de calle**: pianos planos pintados de Mónaco (`kerb_monaco`), bordillo de granito al pie del guardarraíl, acera de losas detrás de él (textura en espacio de mundo, la misma en arcenes, muelle y aceras) y guardarraíles con más postes, placas de patrocinio sin marcas y valla anti-escombros de malla de alambre (textura con transparencia).
- **Boxes** (`MonacoPits`, `tools/blender/make_monaco.py` con `ONLY=pits`): el edificio de boxes permanente del puerto (2004), en vez de los garajes genéricos. Los garajes van entre pilares de piedra crema, cada uno con su rótulo. La planta de hospitality está acristalada, detrás de un balcón con barandilla de vidrio. En la azotea hay una terraza bajo velas blancas, y en las torres de escalera de los extremos ondea la bandera de Mónaco. Mide 12 m de fondo, porque la franja es estrecha.
- **Escenario en Blender** (`tools/blender/tracks/monaco-circuit.blend`): como todos los circuitos (ver *Circuitos en Blender*).

## Circuitos en Blender (`tools/blender/tracks`)

Los 13 circuitos son ahora fijos: lo que se ve en el juego es lo que hay en `tools/blender/tracks/<id>.blend`, exportado a `assets/tracks/baked/<id>.glb`. El trazado sobre el que corre la carrera también sale de Blender.

**Qué hay en cada `.blend`**
- **Trazado**: la curva `Trazado` es la línea central de la pista, con sus alturas. El punto 0 es la línea de salida (la flecha `Salida`) y los puntos van en el sentido de la marcha. El simulador, la IA, los boxes, el DRS y las cámaras la siguen. Las referencias por fracción de vuelta (curvas con nombre, zonas de boxes y DRS) siguen valiendo mientras no se cambie mucho el trazado.
- **Generado**: lo que el juego generó a partir del trazado, en una subcolección por tipo: Suelo, Pista (asfalto, pianos, escapatorias, pit lane), Terraplenes, Muro de boxes, Edificios de boxes, Gradas, Paddock, Monumentos, Cimientos, Vallas publicitarias, Barreras y Paisaje. Se puede retocar libremente.
- **Decorado**: lo colocado a mano. `Decorado/Kenney` es la decoración con modelos de Kenney que pone `decorar.py`.
- **Referencia** (no se exporta): el agua. El juego la sigue dibujando con su shader a esa altura allí donde el suelo queda por debajo.
- **Biblioteca** (oculta, no se exporta): una copia de cada modelo de Kenney. Las piezas de Decorado comparten su malla.

**Flujo de trabajo** (desde la carpeta del proyecto; las variables `BLENDER` y `GODOT` indican los ejecutables si no están en el PATH)
1. Abre `tools/blender/tracks/<id>.blend` y retoca lo que quieras. Duplica con **Alt+D** (copia enlazada) para que las copias compartan malla y el juego las dibuje como multimesh. Un objeto con la propiedad `no_exportar` se queda fuera.
2. `tools/blender/tracks/exportar.sh <id>` (o `todos`) escribe el `.glb` y el trazado (`src/Domain/Track/TrackData.Blender.Generated.cs`, con `tools/trackdata`). Si la curva no se ha tocado, el trazado se conserva exactamente igual, así que las carreras no cambian.
3. Abre Godot (o `godot --headless --import --path .`) para que reimporte el `.glb`.
4. Comprueba con `godot --headless --path . -- --check-baked=<id>`. Lista lo que haya quedado encima de la calzada o del pit lane, desde el asfalto hasta la altura de un coche (las pasarelas y los edificios de boxes que vuelan sobre el pit lane salen siempre).

**Si cambias el trazado**: `tools/blender/tracks/regenerar.sh <id>`.
- Exporta la curva nueva, el juego vuelve a generar el circuito a lo largo de ella (`--bake-track=<id> --bake-out=…`, con ventana) y se sustituye la colección Generado.
- Decorado y las demás colecciones se conservan, pero lo retocado dentro de Generado se pierde: muévelo antes a Decorado.
- Después hay que revisar que la decoración siga en su sitio. `decorar.py` la vuelve a colocar sola.

**Decoración con Kenney** (`blender -b <id>.blend -P tools/blender/tracks/decorar.py -- <id>`):
- Vacía `Decorado/Kenney` y lo vuelve a llenar, siempre con la misma semilla.
- Una pieza solo se coloca si los rayos que se lanzan sobre su base caen en terreno libre (o en el agua, si es un barco) y está a suficiente distancia del trazado, de los árboles, los edificios y las barreras.
- Pone en todos los circuitos:
  - cámaras de TV en el exterior de las curvas más cerradas;
  - torres con pancarta y banderas junto a la salida;
  - carpas de hospitality cerca del paddock;
  - farolas;
  - detalle en el suelo (flores, arbustos y piedras; en Baréin y Yas Marina, rocas, cactus y plantas secas).
- Según el circuito:
  - troncos, tocones y rocas en el bosque (Spa, Austria, Brasil, Monza, Suzuka);
  - vallas de madera en los prados (Silverstone, Austria, Spa, Austin);
  - barcas de remo y veleros en el lago de Albert Park;
  - lanchas y boyas en los puertos de Mónaco y Yas Marina;
  - sombrillas (Melbourne, Yas Marina, Mónaco);
  - los barrios de alrededor (`ciudad.py`, siguiente apartado).

**Barrios** (`tools/blender/tracks/barrios.sh <id>` o `todos`): primero las calles y luego los edificios.
- `ciudad.py` tiene un plan por circuito (`PLANS`). Cada distrito es una cuadrícula de manzanas girada, con sus calles, aceras y pasos de cebra. Una manzana solo existe si cabe entera: lejos de la pista, sin agua, sin pendiente fuerte y sin pisar otro distrito ni un monumento.
- Cada manzana tiene un uso: bloques con patio, casas adosadas o con jardín, oficinas, torres en una plaza, naves, aparcamiento, zona de aficionados o parque. Los edificios se ponen en fila a lo largo de la acera, mirando a la calle.
- Una carretera une los distritos entre sí y con el borde del mapa. Los árboles que pisan una calle se quitan.
- A más de 62 unidades de la pista se usan modelos ligeros. Las casas, los coches y los árboles de calle propios salen de `tools/blender/make_casas.py` y están en `tools/blender/tracks/modelos/`. Lo que queda a esa distancia usa mallas con nombre `…_lejos`, que el juego dibuja sin sombra.
- Las calles son un solo objeto, `FieldsCalles`. El nombre importa: lo que empieza por `Fields` el juego lo trata como suelo (sin sombra).
- `choques.py <id>` cuenta edificios que se cortan entre sí o que pisan la calzada o la pista. `barrios.sh` lo ejecuta y no guarda nada si sale alguno.

**Qué sigue generándose en el juego**: lo que se mueve o lo controla la carrera.
- Es decir: el público, los comisarios, el semáforo, los focos, los carteles de frenada, los paneles LED, los marcadores de boxes y el agua.
- Los generadores siguen ejecutándose al cargar, así que todo eso se coloca igual que antes.
- Los materiales que glTF no admite se recuperan por nombre al cargar (el pavimento de Mónaco y Yas Marina).
- Las copias que comparten malla vuelven a agruparse en multimeshes, así que dibujar el circuito cuesta lo mismo que generado.

Para recrear un `.blend` desde el juego (por ejemplo, de un circuito nuevo):
1. `godot --path . -- --bake-track=<id> --bake-out=/tmp/<id>.glb`
2. `cd tools/trackdata && dotnet run -- dump /tmp <id>`
3. `blender -b -P tools/blender/tracks/track_blend.py -- crear <id> /tmp/<id>.glb /tmp/<id>.trazado.json`
4. Copia el `.trazado.json` a `tools/blender/tracks`.

## Barreras de Bahréin (`tools/blender/tracks/bahrain/pianos_barreras.py`)

Las barreras de Bahréin están hechas en su `.blend`, en Decorado. Después de `regenerar` hay que volver a ejecutar el script (antes de `exportar`), o salen también las generadas. Los pianos son ya los del juego.
- **Barreras** (`Decorado/Barreras nuevas`): los muros de neumáticos generados marcan la línea (la misma distancia a la pista, así que comisarios y carteles siguen detrás) y se quitan. En su lugar van piezas nuevas de una sola tirada, sin huecos en las curvas:
  - un muro pintado de rojo y blanco por el lado de la pista (blanco por arriba y por detrás) y, detrás de él, neumáticos negros modelados en 3D: pilas sueltas de cinco neumáticos (columna de seis lados con sombreado suave, el de arriba con el borde redondeado y el agujero hundido, goma mate), en dos filas al tresbolillo y un poco giradas cada una. Todas comparten una malla (`Neumatico`), así que el juego las agrupa en multimeshes. Las pilas asoman un poco por encima del muro;
  - una valla de seguridad con postes y malla con transparencia, con la parte de arriba inclinada hacia dentro.
- La línea se toma de las barreras generadas, tramo a tramo, y se guarda en `bahrain-circuit.barreras.json`.

## Bahréin v2 (archivado)

Se probó un Bahréin rehecho desde cero en Blender con piezas de Kenney: trazado redibujado sobre OSM (`tools/blender/tracks/bahrain/sakhir.py`) y construcción con `build_bahrain.py`. Quedaba peor que el anterior, así que el juego sigue con el de siempre.
- La v2 está guardada en `tools/blender/tracks/archivo/bahrain-v2/` (`.blend`, trazado y landmarks) y en `assets/tracks/archivo/bahrain-circuit.v2.glb`. Esa carpeta lleva `.gdignore` y el juego no la carga.
- El soporte de escenas hechas a mano sigue en el juego por si se usa en otro circuito:
  - el nodo `EscenaManual`: no corre ningún generador y el público, los mecánicos, los comisarios y los focos se colocan según la escena;
  - `--dump-guides`.

## Radio del equipo

Mensajes de radio de tus dos pilotos y de tu ingeniero, al estilo F1 Manager (`Simulation/TeamRadio.cs`, panel en `RaceHud.Radio.cs`). El panel sale encima de la barra de control, con la foto del piloto (o «ING» para el ingeniero), el color del equipo, un medidor de voz mientras habla y el mensaje entre comillas.

- **Carrera, el piloto habla de**:
  - la salida (posiciones ganadas o perdidas en la primera vuelta);
  - los neumáticos: «empiezan a caer» y «no me quedan, ¿paramos?»;
  - el sobrecalentamiento y la batería baja;
  - la lluvia y la línea seca;
  - los daños;
  - sus errores;
  - los adelantamientos que hace y los que le hacen;
  - cuando tiene el DRS del de delante.
- **Carrera, el ingeniero avisa de**:
  - el safety car y el VSC;
  - la presión del coche de detrás;
  - las banderas azules;
  - la parada hecha;
  - la última vuelta;
  - el resultado.
- **Decisiones**: algunos mensajes traen respuestas que se convierten en órdenes para ese coche. Por ejemplo, BOX ESTA VUELTA / AGUANTA, ¡ATACA! / PACIENCIA, DEFIENDE / CUIDA GOMAS, BOX PARA INTERMEDIOS, MODO RECARGA. El piloto confirma («Box, box. Entendido.»).
- **Libres y clasificación**: al volver a boxes, el piloto comenta la parte del reglaje que peor siente. Tras cada vuelta lanzada de la qualy, cuenta cómo iban los neumáticos (antes estos mensajes salían en Dirección de carrera). El ingeniero avisa si quedáis eliminados.
- **Sin agobiar**:
  - Cada coche espera al menos 22 s de simulación entre mensajes, y el equipo 7 s, salvo lo urgente.
  - Los mensajes van en cola, de uno en uno. Uno sin pregunta dura 7 s (3,5 s si hay otros esperando) y se cierra al tocarlo. Uno con pregunta espera 14 s la respuesta.
  - Si se acumulan más de 4, se descarta la charla más antigua y se conservan las preguntas.
- **Sonido**: un pitido de radio con estática (generado en código) al abrir el canal.

## Yas Marina Circuit (`yasmarina-circuit`)

Circuito nuevo, hecho con el trazado real (`tools/yasmarina/make_yasmarina.py`) y el mismo método que el resto:

- **Trazado**: línea central real del trazado de 2021 (5,281 km, 16 curvas), del GeoJSON de [bacinger/f1-circuits](https://github.com/bacinger/f1-circuits) (MIT, OpenStreetMap). Sentido antihorario, spline Catmull-Rom, 1,3 unidades/m y velocidades con los radios reales. Lo más lento es la horquilla norte (T5) y la chicane T6-T7, al final de la recta de más de 1 km.
- **Altimetría real** (~11 m): lo más alto en la horquilla norte; baja por la recta larga hacia el puerto y la zona del hotel (lo más bajo) y vuelve a subir suave hasta la meta. Curvas en `YasMarinaLandmarks`.
- **Boxes**: pit lane en la recta de meta, entra después de la T16 y sale antes de la T1 (la salida real pasa por un túnel bajo la pista; un carril paralelo no puede cruzarla). Zonas de adelantamiento en la recta de meta y en la recta larga hasta la chicane. Gradas: principal, norte (horquilla), oeste (chicane), sur (T9) y marina.
- **Escenario** (`TrackBuilder.YasMarina.cs`, modelos en `assets/props/yasmarina`, generados con `tools/blender/make_yasmarina.py`):
  - El **hotel sobre la pista**: dos torres curvas a cada lado de la recta entre la T14 y la T15, un puente acristalado por encima y la enorme cubierta ondulada de rombos con **LEDs** que, al ponerse el sol, va cambiando de color (`HotelLights`).
  - El **puerto deportivo** fuera de la T9, con muelle y yates (el agua de Mónaco, ahora general: `TrackLayout.Waterfront`).
  - El edificio de **boxes** blanco con lamas turquesa, y el gran tejado rojo de un parque temático detrás de la horquilla norte (sin logotipos).

## Del atardecer a la noche (`TimeOfDay.Twilight`)

Yas Marina se corre como el GP real: empieza al atardecer y acaba de noche. Durante la sesión la luz recorre `DayCycle` (sol en el horizonte → hora azul → noche con los focos): cielo, sol (color, altura e intensidad), luz ambiente, niebla, brillo de las luces y el suelo del horizonte, y los focos se van encendiendo del todo. La fase sale de la sesión (`RaceController.UpdateDayPhase`): la carrera empieza con el sol poniéndose y es noche cerrada hacia el 60 % de las vueltas; los libres empiezan al atardecer, y la clasificación, en la hora azul y acaba de noche. El tiempo (lluvia, nubes) sigue funcionando encima, y el icono del HUD pasa a luna cuando oscurece. Sirve para cualquier circuito con `TimeOfDay.Twilight`. La escena tiene una sola luz con sombras: hasta la puesta es el sol, bajo al oeste y apagándose; después es la luz principal de los focos, desde arriba, que va subiendo desde cero (el cambio se hace cuando las dos son tenues, así que las sombras no giran ni parece que el sol vuelva a salir). Solo el sol de verdad se dibuja en el cielo.

**Iluminación nocturna**: los focos (`FloodlightPools`) aclaran lo que ya está dibujado en vez de sumar un gris cálido plano, así que los pianos rojos siguen rojos bajo las luces; la luz ambiente de noche es más baja y la luz principal más blanca (pista iluminada, alrededores oscuros), y la neblina del atardecer es más suave. La luz de los focos de noche ya no pinta un sol en el cielo.

**Parrilla**: las casillas de salida se pintan sobre el asfalto normal, una por cada posición y donde se colocan los coches, siguiendo la línea de la pista; si la parrilla llega a la última curva (Silverstone, Madring, Yas Marina) las casillas siguen la curva en vez de piezas rectas del kit.

## Madring (`madring-circuit`)

Rehecho desde cero con el trazado real (`tools/madring/make_madring.py`), con el mismo método que Spa, Bahrain, Barcelona y Silverstone:

- **Trazado**: línea central real (5,47 km, 22 curvas), del GeoJSON de [bacinger/f1-circuits](https://github.com/bacinger/f1-circuits) (MIT, OpenStreetMap). Sentido horario, spline Catmull-Rom, 1,3 unidades/m y velocidades con los radios reales. La meta está en la recta principal, 90 m antes de la T1, con la parrilla detrás. Carrera de día, como el GP real.
- **Altimetría real** (26 m, datos de madring.com): lo más bajo es la T3 (671 m); se sube por la curva rápida de Hortaleza y la T5-T7 hasta la cresta ciega de la T8 (697 m, lo más alto). La Monumental (T12, 550 m) está elevada sobre tierra de relleno y cae en su salida ciega; la zona del parque y las calles de IFEMA bajan suavemente hasta la meta. Las curvas están en `MadringLandmarks`. La Monumental tiene **peralte**: la calzada, los pianos, las barreras y el terraplén de debajo se inclinan hacia el exterior (24 % real, dibujado 1,7 veces más empinado, igual que las alturas), con entrada y salida suaves, y los coches se inclinan con ella. Los peraltes se definen en `TrackLibrary.BankedTurns` y sirven para cualquier circuito.
- **Carteles de frenada en los muros**: donde la barrera va pegada a la pista (circuitos urbanos, muros sin escapatoria), los carteles de 150 / 100 / 50 m van colgados de la barrera con soportes de acero, girados hacia los coches que llegan, como en Mónaco, Bakú o Singapur (`tools/blender/make_wall_boards.py`, `wall_brake_*.glb`). Donde hay escapatoria siguen siendo los bloques sobre la hierba.
- **Boxes**: el pit lane largo va por el interior de la recta principal, con los garajes en los pabellones de IFEMA. Entra después de la T22 y sale antes de la T1. Zonas de adelantamiento en la recta principal y en Hortaleza hasta la T5. Escapatorias solo en T1, T5, T8, la chicane T10, T13, T17 y T20 (el resto son muros). Gradas: principal, T1-T2, T5-T6, T8, el anillo de La Monumental, T13, T17 y T20.
- **Escenario** (`TrackBuilder.Madring.cs`, modelos en `assets/props/madring`, generados con `tools/blender/make_madring.py`):
  - Los **garajes** en módulos, de pabellón de IFEMA: blanco, cristal y lamas azules y bóveda de chapa curva (mismo `PitBuildingSpec` / `AddPitChain`).
  - **Pabellones de IFEMA** detrás de la recta, dentro del bucle de la zona urbana y junto a la T21.
  - La **bandera de España** gigante al final del pit lane.
  - **Bloques de viviendas** de ladrillo de Hortaleza y Valdebebas, los árboles del parque de Valdebebas y las torres de Madrid a lo lejos.

## Circuit de Spa-Francorchamps (`spa-circuit`)

Rehecho desde cero con el trazado real (`tools/spa/make_spa.py`), con el mismo método que Bahrain, Barcelona y Silverstone:

- **Trazado**: línea central real de 7,004 km, del GeoJSON de [bacinger/f1-circuits](https://github.com/bacinger/f1-circuits) (MIT, OpenStreetMap). Sentido horario, spline Catmull-Rom, 1,3 unidades/m y velocidades con los radios reales (radio mínimo 30 m). La meta está en la recta corta entre la Bus Stop y La Source. Lo más lento es La Source; Eau Rouge-Raidillon y Blanchimont se pasan a fondo.
- **Altimetría real** (unos 100 m): desde la meta se baja por La Source hasta Eau Rouge, se sube Raidillon y toda la Kemmel hasta Les Combes (el punto más alto), se baja por Malmedy, Rivage, Pouhon y Fagnes hasta Stavelot (el más bajo) y se vuelve a subir por Blanchimont hasta la Bus Stop. Las curvas están en `SpaLandmarks`.
- **Boxes**: pit lane en el interior de la recta de meta, entre esta y la bajada hacia Eau Rouge. Entra justo después de la Bus Stop y sale antes de La Source. La entrada real sale en la chicane, pero un carril paralelo allí la sigue en zigzag y metía el edificio de boxes en la curva. La salida real rodea la horquilla por dentro, y un carril paralelo no puede seguirla. La parrilla va más apretada (`TrackLibrary.GridSlotUnits`, 19 unidades por casilla en vez de 26) para que las últimas filas quepan en la recta y no queden en la chicane. Zonas de adelantamiento en la Kemmel y en la recta de meta. Escapatorias en La Source, Raidillon, Les Combes, Rivage, Pouhon, Fagnes, Stavelot y la Bus Stop. Gradas: Gold 1-2 en la recta, La Source, Gold 4 en Eau Rouge, Les Combes, Pouhon, Stavelot, Blanchimont y Gold 3 en la Bus Stop.
- **Escenario** (`TrackBuilder.Spa.cs`, modelos en `assets/props/spa`, generados con `tools/blender/make_spa.py`):
  - El **edificio de boxes** en módulos (revestimiento gris, planta acristalada con lamas rojas, tejado volado sobre el pit lane), con el mismo `PitBuildingSpec` / `AddPitChain`.
  - Las **Ardenas** alrededor: laderas empinadas y boscosas, bosque de abetos con algo de roble, plantaciones de abetos en filas, prados con granjas de piedra y zonas de acampada.
  - Los pueblos de **Francorchamps** (junto a La Source) y **Stavelot** (detrás de la curva que lleva su nombre), con casas encaladas y tejados de pizarra.

## Albert Park (`melbourne-circuit`)

Abre la temporada (8 de marzo; Baréin pasa al 12 de abril). Hecho con el mismo método que el resto (`tools/melbourne/make_melbourne.py`):

- **Trazado**: línea central real de 5,278 km, del GeoJSON de [bacinger/f1-circuits](https://github.com/bacinger/f1-circuits) (MIT, OpenStreetMap), con el trazado de 2022 sin la antigua chicane 9-10. Va en sentido horario alrededor del lago, con 1,3 unidades/m y radio mínimo de 30 m. La meta está a 270 m de la curva 1, para que la parrilla quepa en la recta. Las curvas están en `MelbourneLandmarks`.
- **Altimetría**: casi llana, unos 5 m, con la recta de meta arriba y el tramo junto al lago abajo.
- **Boxes**: pit lane en el lado del lago de la recta de meta. Entra tras la última curva y sale antes de la 1 (la salida real se incorpora tras la 2, pero un carril paralelo haría zigzag con ellas).
- **Carrera**: cuatro zonas de DRS (recta de meta, hacia la 3, el tramo junto al lago y hacia la 11). Escapatorias en las curvas 1, 3, 6, 11, 13 y 15. Gradas en la recta de meta, en las curvas 1-2, 3, 6 y 11, junto al lago y en las últimas curvas.
- **El lago** (`TrackLayout.HasLake`): el lago de Albert Park ocupa el interior del circuito. Junto a Lakeside Drive (de la 8 a la 11) llega casi hasta el muro, con solo una franja de palmeras. En el resto hay césped entre la pista y el agua, y una franja más ancha junto a la recta de meta, donde están los boxes y el paddock. Tiene una isla con árboles y orillas en pendiente suave. El agua es verde grisácea, más apagada que la del mar.
- **Escenario** (`TrackBuilder.Melbourne.cs`, modelos en `assets/props/melbourne`, generados con `tools/blender/make_melbourne.py`, siguiendo una vista aérea real):
  - El **edificio de boxes**: garajes blancos, una planta de hospitality acristalada tras lamas gris azuladas, una azotea y una marquesina sobre el pit lane, con torres de escalera acristaladas en los extremos.
  - El **parque**: arboledas de eucaliptos (`gum_tree`), las palmeras canarias de Lakeside Drive y dos clubes de remo en la orilla.
  - **Middle Park y Albert Park**, al oeste y al sur: calles de casas victorianas adosadas (`terrace_row`), con fachadas de ladrillo y verandas de hierro blanco.
  - **St Kilda Road**, al este: bloques de apartamentos y oficinas más allá de los árboles.
  - Al norte, el **perfil del CBD y Southbank**, con una torre alta de corona dorada.

## Paddock

Detrás de los boxes, de dentro afuera: camiones y neumáticos de cada equipo detrás de su garaje, el paseo (con gente andando), un motorhome por equipo en el mismo orden que los garajes, y detrás el centro de prensa, la zona de televisión, el centro médico y el helipuerto, todo vallado y con tornos. Al principio del paseo está el corralito de entrevistas. Lo tienen todos los circuitos (`Paddock.Circuits`).

Para añadir otro circuito con sitio detrás de los boxes basta con ponerlo en esa lista y regenerar su `.blend`: `OpenSite` centra los motorhomes en el edificio y reparte los servicios por detrás. Si el edificio es corto, cada equipo lleva un camión en vez de dos. Barcelona tiene su propio reparto (`BarcelonaSite`).

En Barcelona, el tramo de la T5 a la T8 está 2,7 unidades más hacia el interior que en el trazado real: con los coches y la pista a escala grande, sus barreras se metían en la salida de boxes y en la escapatoria de la T2.

**Madring** es como en el GP de 2026, dentro de IFEMA (`IfemaSite`): el paseo atraviesa dos pabellones. McLaren y Mercedes van al aire libre al principio; Red Bull, Ferrari y Williams en el primer pabellón; en medio, uno cerrado con la prensa; Racing Bulls, Aston Martin y Haas en el segundo; y Audi, Alpine y Cadillac fuera al final, con la pista de pádel detrás. Los garajes siguen ese mismo orden (`PitBoxes.RealOrders`, que usan también el simulador y el servidor). Los pabellones (`hall`) son acristalados para que se vea el interior; los reales son opacos. Fuentes: [OKDIARIO](https://okdiario.com/deportes/secreto-mejor-guardado-del-paddock-madring-seis-11-motorhomes-estan-dentro-pabellones-ifema-20263949) y [Kym Illman](https://www.kymillman.com/the-paddock-report/behind-the-lens/will-the-madrid-f1-track-be-ready-in-time/).

**Fuera de Europa** no hay camiones: detrás de los garajes va el material de carga (`freight`) y el paddock es más estrecho (`_flyaway`).

- **Melbourne** (`LakeSite`): cabañas de dos plantas (`cabin_a/b`) con terrazas de madera sobre el lago, y fuera de los tornos el Melbourne Walk, donde los pilotos entran entre los aficionados. El edificio de boxes sigue siendo el antiguo; en la realidad se derribó tras el GP de 2026.
- **Yas Marina** (`MarinaSite`): las villas permanentes de los equipos (`villa_a/b`), con terraza en la azotea, entre los boxes y un puerto con yates. En el juego el hotel queda justo detrás de los primeros garajes, así que la fila empieza a su lado.

- **Spa** (`DeckSite`): el paddock de arriba, alargado desde los boxes hacia la chicane sobre una plataforma con columnas, a la altura de los garajes. Los camiones de los equipos aparcan debajo, junto al borde, y una escalera une los dos niveles. En la realidad los motorhomes están repartidos entre los dos; aquí van todos arriba. Televisión y servicios, en el suelo, fuera de los tornos. Fuentes: [Autosport](https://www.autosport.com/general/news/spa-treatment-5078416) y [Red Bull](https://www.redbullracing.com/int-en/bulls-guide-to-the-paddock).
- **Baréin** (`OasisSite`): edificios de equipo permanentes a los dos lados de un paseo ancho, con isletas de cuatro palmeras y guirnaldas de luces en medio (`palm_island`). En el juego la pista pasa pegada por detrás de los boxes, así que van al lado y no detrás; el material de carga sí queda tras los garajes. Fuente: diario del paddock de RaceFans, 2022.
- **Austin** (`InfieldSite`): módulos temporales en la franja entre los boxes y el último sector, al pie de la torre. Los boxes suben con la recta y el paddock con ellos. Televisión y servicios, detrás de la grada.
- **Interlagos** (`LaneSite`): el más apretado, un pasillo estrecho entre los garajes y los módulos, cerrado al final, donde están los últimos equipos. Encima, la cubierta de lona del paddock (`canopy`). El edificio de boxes (`tools/blender/make_brasil.py`) sustituye a los garajes de Kenney: persianas grises entre pórticos blancos, una planta acristalada encima y un tejado fino sobre el pit lane con el canto verde y amarillo.

- `src/Game/Paddock.cs` lo monta al cargar el circuito (no va en el glb horneado): los colores salen de `Teams` y el orden de `PitBoxes`. Todo se coloca en los ejes del edificio de boxes: `a` a lo largo, `d` alejándose de la pista.
- Modelos: `tools/blender/make_paddock.py` → `assets/props/paddock` (los vehículos, con `make_vehicles.py`). El material `Team` toma el color de cada equipo.
- Rótulos: `tools/paddock/make_signs.py` junta en `team_signs.png` los escudos que ya usa el juego y los nombres. Hay que repetirlo si cambia un escudo, un nombre, un color o el orden de los equipos.
- En el `.blend` del circuito, `Referencia/SueloPaddock` marca el terreno que ocupa: déjalo libre. `track_blend.py -- despejar <id>` quita lo que haya de `Decorado` encima.

## Paradas en boxes

- **Un box por equipo** (`PitBoxes`, en el dominio): repartidos por la parte recta del pit lane, en el mismo orden que los puestos del muro. Los usan igual la simulación (servidor y cliente) y la vista 3D. Los dos coches de un equipo comparten box, como en la F1; si entran a la vez, el segundo espera detrás hasta que sale el primero (el oficio del equipo en paradas dobles sigue contando).
- **La vista** (`PitCrews`): sobre las puertas de los garajes hay un cartel por piloto (dorsal y apellido, en el color del equipo). Donde caben, cada piloto tiene su puerta; en los pit lanes cortos los dos comparten la del equipo, con medio cartel cada uno (`AssignDoors`; las puertas las apunta `TrackBuilder.PitDoors` al montar el edificio). Fuera no hay nadie: cuando su coche va a entrar sube la puerta y salen los 15 mecánicos (tres por rueda: pistola, el que quita y el que pone; dos gatos y el de la piruleta). El coche sube en los gatos, salen las ruedas viejas y entran las nuevas, y al irse vuelven al garaje y se cierra. El ritmo sale de lo que dura esa parada (`RaceCarState.PitStopSeconds`).
- Las **ruedas** son las del propio modelo del F1 (`CarView.WheelModels`), con la franja del compuesto que quitan y del que ponen. Los coches que solo pasan van por el carril rápido, separados de los boxes. Los mecánicos (`crew_*`, `tools/blender/make_people.py`) llevan casco integral y torso del color del equipo, y pantalón oscuro.

## Coches parados y comisarios

- Cuando un coche se queda parado junto a la pista salen cuatro comisarios (`RecoveryCrew`): saltan la barrera más cercana, corren hasta él, dos empujan por detrás y uno desde el lado de la pista, y el cuarto avisa con bandera amarilla unos metros antes. Lo arriman a la barrera (o lo adelantan en paralelo si no hay sitio), vuelven a saltarla y se van. El coche se retira cuando ninguna cámara lo está mirando.
- Los sitios se calculan a lo largo de la pista (metros desde el coche, metros desde el centro) con la distancia real de la barrera (`TrackBuilder.WallBays`, `PitWallLateral`), así que nadie queda dentro de los neumáticos.
- Las piernas y los brazos se mueven en el shader (`CrowdBuilder.RunnerMaterial`, con la zancada en el color de la instancia); lo usan también los mecánicos.
- Los focos de boxes van apoyados en el borde del tejado (`EaveM` / `EaveHeightM` de cada edificio). En las gradas, cada módulo lleva los suyos (`AddStandLights`): un bastidor con tres focos sobre el borde del techo o de las velas, o en postes sobre el muro de atrás si no hay techo. Se colocan en los metros del propio módulo, así que siguen sus curvas.

## Circuit of the Americas (`austin-circuit`)

Sustituye al circuito inventado Summit como GP de Estados Unidos (25 de octubre). Hecho con el mismo método que Albert Park (`tools/austin/make_austin.py`):

- **Trazado**: línea central real de 5,513 km, del GeoJSON de [bacinger/f1-circuits](https://github.com/bacinger/f1-circuits) (MIT, OpenStreetMap). Sentido antihorario, 1,3 unidades/m, radio mínimo de 30 m y pista algo más ancha que el resto (como la real). La meta está a 270 m de la curva 1, con la parrilla en la recta. Las 20 curvas están en `AustinLandmarks`. 56 vueltas.
- **Altimetría real** (unos 41 m): la subida empinada de la recta de meta a la horquilla de la curva 1 (lo más alto), la bajada por las eses (3-9) y la 10 hasta la horquilla de la 11, la recta de atrás cayendo hasta la 12 (lo más bajo), y la vuelta subiendo suave por el estadio (12-15), la derecha de tres vértices (16-18), la 19 y la 20.
- **Boxes**: pit lane en el interior de la recta de meta; entra tras la 20 y sale antes de la 1 (la salida real se incorpora después). DRS en la recta de meta y en la recta de atrás hasta la 12. Escapatorias en las curvas 1, 9, 11, 12, 15, 18 y 20. Gradas: la principal frente a los boxes, la 1 en la colina, las eses, la 12, el estadio (13-15) y la 19-20. Clima de Texas en octubre: cálido, alguna tormenta (12 % de lluvia por sesión, 26 °C).
- **Escenario** (`TrackBuilder.Austin.cs`, modelos en `assets/props/austin`, generados con `tools/blender/make_austin.py`; `.blend` en `tools/blender/tracks/austin-circuit.blend` como el resto):
  - El **edificio de boxes** en módulos: garajes grises con una franja roja, dos plantas acristaladas de hospitality, azotea y marquesina sobre el pit lane.
  - La **torre de observación** dentro de la derecha de las curvas 16-18: núcleo de hormigón, mirador acristalado arriba y el "velo" de tubos rojos que se abre en la base como una carpa (forma simplificada propia). Al lado, el **anfiteatro** con su vela blanca y el césped en gradas.
  - La **pradera de Texas**: encinas (`live_oak`) solas o de dos en dos, olmos en grupos, hierba alta y algún granero rojo en las fincas de alrededor.

## Red Bull Ring (`austria-circuit`)

Rehecho desde cero con el trazado real (`tools/austria/make_austria.py`), con el mismo método que Spa, Bahrain, Barcelona y Silverstone:

- **Trazado**: línea central real de 4,318 km, del GeoJSON de [bacinger/f1-circuits](https://github.com/bacinger/f1-circuits) (MIT, OpenStreetMap). Sentido horario, spline Catmull-Rom, 1,3 unidades/m y velocidades con los radios reales (radio mínimo 30 m). La meta está en la recta principal, unos 215 m antes de la T1: se adelantó 116 m para que quepa la parrilla, y `AustriaLandmarks` cuenta desde ahí. Lo más lento son las horquillas de Remus (T3) y Schlossgold (T4).
- **Altimetría real** (unos 63 m): desde la T10 (lo más bajo) la recta principal sube hasta la Niki Lauda (T1) y se sigue subiendo por toda la recta del kink de la T2 hasta Remus (lo más alto); a partir de ahí la vuelta es cuesta abajo: la recta hacia Schlossgold, la 5, las izquierdas largas 6 (Rauch) y 7 (Würth), la 8 y las dos últimas derechas, la 9 (Jochen Rindt) y la 10. Las curvas están en `AustriaLandmarks`.
- **Boxes**: pit lane en el interior de la recta principal; entra después de la T10 y sale antes de la T1 (la salida real se incorpora después, por dentro de la curva). Tres zonas de adelantamiento: la recta principal, la subida de la T1 a Remus y la bajada hacia Schlossgold. Escapatorias en T1, T3, T4, T6, T7, T9 y T10. Gradas: Start-Ziel en la recta, Steiermark en la T1, Remus, Schönberg en Schlossgold, Rauch y la bajada de la T9-T10.
- **Escenario** (`TrackBuilder.Austria.cs`, modelos en `assets/props/austria`, generados con `tools/blender/make_austria.py`):
  - El **edificio de boxes** en módulos: garajes azul marino, una franja blanca con línea roja, dos plantas de cristal oscuro inclinadas hacia la pista y una marquesina blanca que se curva sobre el pit lane, con torres blancas en los extremos (mismo `PitBuildingSpec` / `AddPitChain`).
  - El **toro de acero** gigante en la ladera junto a la subida a Remus (acero liso, sin logotipos).
  - El **Murtal** alrededor: laderas empinadas de abetos y alerces, prados alpinos con cabañas de heno (*Heustadl*) y granjas estirias con balcones de geranios, y el pueblo de **Spielberg** por debajo de la recta principal, más una aldea detrás de Schlossgold.

## Bahrain International Circuit (`bahrain-circuit`)

Rehecho desde cero con el trazado real (`tools/bahrain/make_bahrain.py`), con el mismo método que Barcelona y Silverstone:

- **Trazado**: línea central real del Grand Prix (5,412 km), del GeoJSON de [bacinger/f1-circuits](https://github.com/bacinger/f1-circuits) (MIT, OpenStreetMap). Spline Catmull-Rom, 1,3 unidades/m y velocidades con los radios reales (radio mínimo 32 m, para no deformar las horquillas). La meta está 290 m antes de la T1. Las más lentas son las horquillas de T1, T8 y T10 (100-106 km/h).
- **Altimetría real** (unos 18 m): lo más bajo está en la frenada de la T1; se sube por la recta hacia la T4, por las eses T5-T7 y hasta la T10 (lo más alto); luego se baja por la recta de atrás hacia la T11 y por T13-T14 hasta la recta de meta. Las curvas T1-T15 están en `BahrainLandmarks`.
- **Boxes**: pit lane en el interior de la recta principal, con el paddock dentro del circuito. Entra en la T15 y sale antes de la T1. Tres zonas de adelantamiento (recta principal, recta hacia la T4 y recta de atrás). Escapatorias en T1, T4, T8, T10, T11, T13 y T14. Gradas: Principal (con toldos de vela), T1, University (hacia la T4), la horquilla de la T8 y Victory (T13-T14).
- **Escenario** (`TrackBuilder.Bahrain.cs`, modelos en `assets/props/bahrain`, generados con `tools/blender/make_bahrain.py`):
  - El **edificio de boxes** en módulos y tonos arena, con una celosía tipo mashrabiya en la planta acristalada (mismo `PitBuildingSpec` / `AddPitChain` que Barcelona y Silverstone).
  - La **Torre Sakhir** (BIC Tower) en el interior de la T1, casi en la T2, hecha a partir de fotos de referencia: nueve plantas redondas que se ensanchan hacia arriba, con barandillas blancas que se iluminan de noche, vestíbulo acristalado bajo una marquesina ancha y una cubierta de carpa con agujas y la bandera.
  - **Jaimas** de hospitalidad a rayas detrás de la tribuna principal.
  - El **campo petrolífero de Sakhir**: grupos de bombas de varilla (pumpjacks) por las dunas, además de las palmeras, los cactus y las rocas del bioma de desierto y los focos de la carrera nocturna.

## Circuit de Barcelona-Catalunya (`barcelona-circuit`)

Rehecho desde cero con el trazado real (`tools/barcelona/make_barcelona.py`), con el mismo método que Silverstone:

- **Trazado**: línea central real de 4,657 km, del GeoJSON de [bacinger/f1-circuits](https://github.com/bacinger/f1-circuits) (MIT, OpenStreetMap). Es el trazado actual, sin la chicane final desde 2023. Spline Catmull-Rom, 1,3 unidades/m y velocidades con los radios reales. La meta está en la recta principal, a 530 m de la última curva, para que quepa la parrilla.
- **Altimetría real** (unos 30 m): la recta baja hacia T1-T2, la T3 sube hasta Repsol, se baja a Seat, se sube por T7-T8 hasta Campsa (el punto más alto) y la recta de atrás se hunde hasta La Caixa (el más bajo). Las curvas T1-T14 están en `BarcelonaLandmarks`.
- **Boxes**: pit lane en el interior de la recta principal (el paddock real está dentro del circuito). Entra en la última curva y sale antes de la T1. Zonas de adelantamiento en la recta principal y en la de atrás. Escapatorias en T1, T3, Repsol, Seat, Campsa, La Caixa, T12 y la última curva. Gradas reales: Principal, J, K/E/F, A, L, M, S, N, B, G, C y H.
- **Escenario** (`TrackBuilder.Barcelona.cs`, modelos en `assets/props/barcelona`, generados con `tools/blender/make_barcelona.py`):
  - El **edificio de boxes** en módulos (garajes, planta acristalada con lamas y tejado volado sobre el pit lane, torres de escalera en los extremos).
  - La **torre del marcador** junto a la salida de boxes.
  - El **Vallès** alrededor: campos secos de cebada y rastrojo, olivares, masías, zonas de acampada, pinos, el pueblo (Montmeló) con tejados de terracota, un polígono industrial y las colinas del valle detrás.
- El edificio de boxes por módulos es común con el Wing de Silverstone (`PitBuildingSpec` / `AddPitChain`), igual que los campos (`FieldStyle`).

## Silverstone (`silverstone-circuit`)

Rehecho desde cero con el trazado real (`tools/silverstone/make_silverstone.py`):

- **Trazado**: línea central real del Grand Prix (configuración Arena, 5,891 km), GeoJSON de [bacinger/f1-circuits](https://github.com/bacinger/f1-circuits) (MIT, OpenStreetMap). Va en sentido horario, con 720 muestras a 1,3 unidades/m (la misma proporción que Barcelona). Se pasa por un spline Catmull-Rom para que las curvas sean arcos y no polígonos, y las velocidades salen de los radios reales. La meta está en la Hamilton Straight, justo antes de Abbey, para que la parrilla de 22 coches quepa en la recta.
- **Altimetría**: es un antiguo aeródromo de la RAF y casi plano, con unos 11 m entre Vale (el punto más bajo) y la cresta entre Copse y Maggotts (el más alto). Los puntos de referencia (Abbey, Farm, Village, Loop, Aintree, Wellington, Brooklands, Luffield, Woodcote, Copse, Maggotts-Becketts-Chapel, Hangar, Stowe, Vale, Club) están en `SilverstoneLandmarks`.
- **Boxes**: el pit lane va por el interior, como el real, junto a la Hamilton Straight: entra en Club y sale en Abbey/Farm. Zonas de adelantamiento en la Wellington Straight y la Hamilton Straight. Escapatorias en Village, Loop, Brooklands, Luffield, Copse, Stowe, Vale y Club.
- **Escenario** (`TrackBuilder.Silverstone.cs`, modelos en `assets/props/silverstone`, generados con `tools/blender/make_silverstone.py`):
  - El **Wing**: boxes, dos plantas acristaladas de Paddock Club y el gran tejado en forma de ala volando sobre el pit lane. Se monta en módulos de 12 m a lo largo de todo el pit lane, con las puntas del ala levantadas en los dos extremos.
  - Los **antiguos boxes** de la recta National (entre Woodcote y Copse) y la **sede del BRDC** en Woodcote.
  - **Pasarelas** sobre las rectas Wellington, National y Hangar.
  - Dos **hangares** de la guerra junto a la Hangar Straight.
  - Las **pistas del aeródromo** en el infield.
  - El **campo inglés** alrededor: parcelas de cultivo y pasto con setos y robles, bosquecillos y campings de aficionados.
- **Gradas reales**: International Pits Straight (enfrente del Wing), Abbey, Farm, Village, Aintree, Brooklands, Luffield, Woodcote, National Pit Straight, Copse, Maggotts, Becketts, Chapel, Stowe, Vale y Club.

## Dificultad de adelantamiento por circuito

`TrackDefinition.OvertakingDifficulty` (0 = fácil, 1 = casi imposible, en `TrackLibrary`): Barcelona 0.70, Madring 0.55, Silverstone 0.40, Austria 0.35, Interlagos y Spa 0.30, Bahréin 0.25, Monza 0.20. En `TrafficModel.PassOpportunity`, un coche atascado detrás de otro solo se abre a adelantar en las zonas de Overtake Mode o en una parte de los 40 tramos de la vuelta que baja con la dificultad. Al doblar siempre se puede. Además, un adelantamiento solo cuenta si la nueva posición se mantiene 2,5 s (las peleas rueda a rueda y los cambios por paradas en boxes ya no cuentan).

## Tiempos y nivel de agua (estilo Motorsport Manager)

Tocar la carrera (fuera de los paneles del HUD) cambia la cámara; dos toques seguidos ocultan o muestran los paneles (`RaceHud.Gestures.cs`; arrastrar y pellizcar siguen moviendo la cámara). Tres pestañas arriba en el centro: **CARRERA · TIEMPOS · CLIMA**. La barra de abajo se queda en lo esencial (menú, pausa, vuelta y velocidad); la cámara y ocultar los paneles están en el menú (☰). Ocupan toda la pantalla por encima de la barra, son semitransparentes para seguir viendo la carrera y apartan la clasificación y las tarjetas de los pilotos mientras están abiertas (`RaceHud.Timing.cs`, `RaceHud.Weather.cs`).

- **Tiempos**: todos los coches con intervalo, diferencia al líder (o vueltas perdidas), última y mejor vuelta, el último paso por cada sector, paradas y neumático con su edad. Morado = mejor de la sesión, verde = mejor personal, amarillo = más lento. La simulación cronometra cada sector (tercios de la vuelta, interpolado dentro del tick) y en carrera también cada vuelta (`RaceCarState.Sector1-3`, `BestSector1-3`). Las tarjetas de tus pilotos muestran sus tres sectores y su última vuelta con los mismos colores.
- **Nivel de agua en pista**: una columna por vuelta, desde la que se está corriendo: su altura es el agua que habrá en la pista y su color el neumático que pide (amarillo seco, verde intermedios, azul lluvia extrema); las gotas encima, las vueltas en que llueve. Debajo, en vueltas, cuándo cambia la pista. En libres y clasificación cuenta vueltas desde ahora (+1, +2...). Lo que ves depende del **Centro de datos** de la Sede (`Eras.ForecastLaps`):
  - Nivel 1: sin previsión, solo el agua que hay ahora (no sabes que llueve hasta que cae).
  - Nivel 2 y 3: 3 y 6 vueltas, solo la franja (seco / intermedios / lluvia extrema) y con algún error de vueltas.
  - Nivel 4: 12 vueltas, el agua y la lluvia, casi sin error.
  - Nivel 5: 25 vueltas, exacto: en qué vuelta empieza a llover (y si flojo o fuerte), cuándo para y en qué vuelta se seca para los neumáticos de seco.
  - El servidor manda los chubascos y el agua esperada cada dos minutos (`WeatherInfo.Radar`, `WetnessAhead`); cada móvil lo pasa a vueltas y lo filtra según su Centro de datos (las carreras rápidas usan el nivel 3).

## Clima por circuito

Cada circuito tiene, además del horario, su clima del fin de semana (`TrackDefinition.Weather`, en `TrackLibrary.Climate`). Se define con cuatro valores: la probabilidad de lluvia en cada sesión, qué parte de los chubascos son fuertes, lo cambiante que es el tiempo y la temperatura del aire.

| Circuito | Lluvia por sesión | Chubascos fuertes | Cambiante | Aire |
|---|---|---|---|---|
| Bahrain (noche) | 3 % | 20 % | baja | 27 °C |
| Madring | 10 % | 35 % | media | 28 °C |
| Barcelona | 15 % | 25 % | media | 24 °C |
| Monza | 12 % | 40 % | media | 26 °C |
| Austin | 12 % | 40 % | media | 26 °C |
| Austria | 32 % | 50 % | alta | 23 °C |
| Silverstone | 38 % | 30 % | alta | 19 °C |
| Interlagos | 45 % | 50 % | muy alta | 21 °C |
| Spa | 52 % | 40 % | muy alta | 17 °C |

- **Sorteo** (`SessionWeather`): cada sesión sortea con la semilla del GP si llueve y, si llueve, cuántos chubascos hay, cuándo empiezan y con qué fuerza. Puede empezar en mojado. La pista se moja rápido (unos 100 s) y se seca despacio, más deprisa con coches rodando y calor.
- **Efecto en pista** (`WeatherModel`): en mojado todos van más lentos (hasta un 10 %), y cada compuesto tiene su rango. El seco sirve hasta que la pista está húmeda, el intermedio desde un 17 % de agua y el de lluvia extrema desde un 68 %. Con el neumático equivocado se pierden segundos por vuelta, la goma se enfría (o se quema si es de lluvia en una pista que se seca) y hay más errores, también sin rival cerca.
- **Estrategia**: la IA para cuando el cambio compensa la parada, mirando el pronóstico si la pista se moja y el estado actual si se seca; cada piloto arriesga más o menos. Con tu coche, el ingeniero solo lo mete en boxes si va claramente con el neumático equivocado; el resto de decisiones son tuyas. En carrera mojada no hace falta usar dos compuestos de seco. Si la salida es en mojado, todos salen con lluvia y la pantalla de estrategia lo ofrece.
- **HUD**: junto a la cabecera de la sesión hay un indicador con el icono del tiempo, la temperatura del aire y de la pista, y si llueve o cuánto agua hay. Al pulsarlo se abre el pronóstico de los próximos 30 minutos en tramos de 5, con la probabilidad del circuito. En libres y clasificación puedes montar intermedios o de lluvia (cada coche tiene juegos de lluvia).
- **3D** (`WeatherEffects`): gotas alrededor de la cámara según la intensidad, cielo y luz grises y una imagen más apagada con la pista mojada.
- **Focos**: todos los circuitos tienen torres de focos orientadas a la pista, y las gradas y los boxes llevan luces en el techo. Están siempre encendidos de noche, a media potencia al atardecer y se encienden solos cuando se nubla o llueve. La luz en pista no son luces de Godot: el renderizador móvil solo admite 8 por malla y la pista es una sola malla, así que `FloodlightPools` añade una pasada de superposición compartida por todo el mundo (pista, suelo, gradas, público y coches) con los círculos de luz de los 48 focos más cercanos a la cámara (16 en calidad baja y 32 en media).
- **Menú de carrera** (☰, `RaceHud.Menu.cs`): pausa la sesión mientras está abierto (salvo en directo). A la izquierda, los ajustes con todas sus opciones a la vista; a la derecha, simular la sesión, otro GP, el circuito, el clima (real, seco o lluvia) y salir. Lo que hace perder la sesión pide confirmación.

## Tarjetas de los pilotos (compactas)

En libres, clasificación y carrera cada tarjeta es compacta (`RaceHud.Quick.cs`):
- Cabecera: posición en una ficha blanca, apellido, escudería y estado, y el retrato sobre el color del equipo en su propia ficha redondeada, dentro de la tarjeta.
- Tres lecturas: el neumático (anillo de color con su letra y el % que le queda) y, según la sesión, las diferencias delante/detrás (carrera) o la última y la mejor vuelta (libres y clasificación, en morado si es la mejor).
- Controles: en carrera, CUIDAR · NORMAL · ATACAR como un selector, que mueve también la batería (atacar la gasta, cuidar la recarga, normal equilibrado) con su barra de carga debajo; en el garaje, los cinco compuestos para tocar el que montas, y el juego y la vuelta de salida (clasificación) o el REGLAJE (libres); en pista, qué hace el coche y la temperatura de las gomas.
- Una acción principal: LLAMAR A BOX / SALIR A PISTA / VOLVER AL GARAJE (en ámbar cuando está pedida).
- La cabecera o "MÁS ÓRDENES" abre la tarjeta completa de ese piloto (pestañas, batería, sectores, prioridad, estrategia, coche); la otra se queda compacta.

## Sin asistencia de lluvia para el jugador

Los coches del jugador no entran solos por el tiempo ni cambian el neumático elegido: si el plan dice secos con la pista inundada, salen con secos (`PlayerDriverController`). Entran cuando lo pide él (botón, radio o su plan), por un neumático destrozado o por la parada obligatoria. Las respuestas de radio «BOX PARA INTERMEDIOS» y «BOX PARA SECOS» piden ese neumático (los secos: el siguiente seco de su plan, si no medio). La IA sigue con su asistencia.

## Pretemporada (`LocalGameApi.Preseason.cs`, `Screens.Preseason.cs`)

Paddock › **Pretemporada** (`Screens.PreseasonTest.cs`): siempre **cinco días** (no se configura), en orden; arriba una tira con el día en que estamos. La IA pasa por lo mismo.
- **Día 1 · presentación del coche**: el coche en la plataforma, su **concepto** para toda la temporada (equilibrado; mucha carga: curvas rápidas y lentas +1,5, punta −1,5, aceleración −0,5; o poca resistencia: punta +1,5, aceleración +1, curvas −1,25; mueve puntos del coche con `WithConcept`, se puede cambiar hasta la primera tanda y se mantiene la temporada siguiente) y el tamaño del evento: sin presentación (gratis), online (300 K $, +10 %) o gran presentación (2 M $, +20 %), que es lo que pagan de más los patrocinadores toda la temporada (`HypeFactor`). El coche espera bajo una tela del color del equipo (`CarCover`, que se amolda al modelo) hasta **DESTAPAR EL COCHE**: se paga en el momento y ya no se cambia el evento (si nadie lo destapa, sale a medianoche con lo elegido). **Los rivales** enseña los coches ya presentados y su concepto; los de la IA salen desde la primera mañana.
- **Días 2–4 · test en Baréin** (reglas en `Domain/PreseasonTest.cs`, estado en `LocalGameApi.PreseasonTest.cs`). Cada coche nuevo nace con **3 o 4 problemas ocultos** de ocho (rebotes, alerón, tracción, frenos, neumáticos, consumo, motor, caja), leves, serios o graves, en cuatro áreas: aerodinámica, reglaje, ritmo de carrera y fiabilidad. El rodaje inicial deja una pista de dónde está el peor.
  - **Dos tandas al día**, mañana y tarde: se elige qué mirar (una de las cuatro áreas o los rivales) y el piloto. Suma evidencia, sobre todo en su área, según la habilidad que pide el plan (constancia, ritmo o neumáticos) y el ingeniero de ese coche. Con bastante evidencia sale un **síntoma**; con más, el problema se **encuentra y se arregla**. Cada plan deja además un extra: diseños un día antes, tiempo rápido en la tabla, química, +1 % de fiabilidad o rivales mejor medidos.
  - La tanda corre **al momento** y a veces surge un **imprevisto** con dos salidas (fuga, tormenta de arena, suelo roto, bandera roja, una corazonada del piloto, un rival con piezas nuevas): cuestan tiempo, dinero, fiabilidad o riesgo.
  - A **medianoche** se ruedan solas las tandas que falten (cunden un 60 %) y sale la tabla de tiempos pública. **Los rivales** responde primero cuántos son más rápidos que tú, van a tu ritmo o son más lentos, y pone cada equipo en una escala contigo como línea (la barra es lo que dudan los ingenieros, más corta cuanto más se les mira), junto a su vuelta de la tabla; se ordena por ritmo o por tabla y marca los equipos de otros jugadores. A los rivales se les juzga por el coche con el que rodaron, no por lo que hayan montado después; si el tuyo ha cambiado desde la tabla, lo dice. Antes de la primera tabla explica cuándo sale; esconder el ritmo engaña a la tabla y ensancha la estimación que otros hacen de ti.
  - Lo que **no se encuentra** va a la temporada: 4 GP si no dio la cara, 2 si dejó síntoma (menos en calendarios cortos). Quita puntos al coche (0,1–0,5 s por vuelta en total), gasta más goma o gasolina, o avería más (`IssueFactor`). El primer GP dice qué es y un aviso cuenta cuándo se soluciona; el Paddock lo recuerda.
  - Una pretemporada empezada con el test antiguo (programas en los días 1–3, presentación el día 4) acaba con él (`OldTest`, `BuildPreseason`).
- **Día 5 · reunión con la junta**: según la posición media en el test propone el objetivo en constructores (≤1,5.º título, ≤3,5.º top 3, ≤6.º top 5, si no top 8) y acepta uno más ambicioso o uno más prudente. Adelanta dinero de desarrollo al empezar la temporada (6/4/2/0 M $), paga un premio si se cumple (25/12/6/3 M $) y multa si no (10/6/3/0 M $) al final, con un mensaje. La IA acepta su propuesta.
  - **Una condición** (`LocalGameApi.Board.cs`): tras elegir el objetivo se le puede pedir una cosa, con dos intentos y la probabilidad a la vista (sube 30 puntos con un objetivo más ambicioso, baja 30 con uno más prudente y 15 por cada negativa): *más dinero ahora* (+3 M $ de desarrollo, premio −25 %), *menos multa* (la mitad, premio −10 %), *doble o nada* (premio +50 %, multa +60 %, mínimo 2 M $) o *un reto extra* (un piloto arriba en el Mundial o puntuar en varios GP, con premio de 2 a 6 M $ y sin multa). Si acepta, el trato queda cerrado y el objetivo fijado.
  - A la derecha, el trato, la parrilla que esperan los ingenieros y cómo salió el coche del test.
- **Sede › Junta**: el objetivo, el reto extra y cómo va, lo que está en juego, cómo vamos en constructores (con los puntos que faltan o sobran) y la tabla con la línea del objetivo, también al acabar la temporada (el Paddock también lo avisa: «Objetivo: top 5 · vais 7.º»).
- API: `GET/PUT /league-teams/{id}/{teamId}/preseason`.

## Personal real de la F1 2026 y especialidades

- **Dónde se edita** (`staff_members` en Supabase): los reales viven en la tabla `public.staff_members` (`catalog_id`, `identity` con nombre, país y nacimiento, `role`, `base_stats`, `potential_base_stats`, `specialties`, `active`, `sort`, `notes`). El servidor la lee al arrancar y cada 5 minutos (`StaffSource`): lo que cambies ahí llega al catálogo y a las ligas sin build nueva (un miembro nuevo entra libre en todas; `active = false` lo saca del catálogo). `catalog_id` es el id que usan las ligas: no lo cambies al editar. Si Supabase no responde, se usa la lista del código (`StaffRoster.cs`). Los inventados siguen generándose en el código, con ids fijos.
- **API** (servidor de Render): `GET /staff/members` (activos; `?all=1` todos), `POST /staff/members`, `PUT /staff/members/{id}`, `DELETE /staff/members/{id}` (id = el uuid de la fila). Las escrituras piden la cabecera `X-Admin-Key` igual a la variable `ADMIN_KEY` del servidor. Al crear o editar, si no mandas `baseStats` y sí un `overall`, las estadísticas se generan alrededor de él. Ejemplo: `{"identity":{"firstName":"Ana","lastName":"Pérez","country":{"code":"ES","name":"España"},"dateOfBirth":"1990-05-01"},"role":"DEPARTMENT_CHIEF","overall":80,"specialties":["AERO"],"sort":60}`.
- **Borrar ligas online** (admin, sin deshacer): `DELETE /admin/leagues` borra todas (responde cuántas y sus nombres) y `DELETE /admin/leagues/{id}` una, con todo lo que tienen. Piden la cabecera `X-Admin-Key`.
- **La app online** toma el catálogo del servidor (`GET /staff`) al abrir una liga, así que ve los cambios sin actualizarse.

- **Media de los pilotos con bonus** (`RaceOverall`): la media que se ve (ficha, cambio de piloto, mercado, contratos, parrilla) es con la que corre: su media (con el entrenamiento) más el bonus de temporada y la forma. En la ficha, debajo, «MEDIA · BASE X» cuando difieren.

- **Catálogo** (`StaffRoster.cs`, `StaffCatalog`): los ingenieros de pista empiezan por los 24 reales de 2026 (Lambiase, Bonnington, Joseph, Stallard…, incluidos los segundos ingenieros de Aston Martin) y los jefes de departamento empiezan por los 35 jefes técnicos reales de los 11 equipos (Newey, Allison, Marshall, Prodromou, Waché, Serra, Gualtieri, Key…); detrás van inventados (hasta 38 ingenieros y 71 jefes) y todo el pit crew. La valoración de cada uno es una estimación del juego y los años de nacimiento son aproximados; la experiencia sigue a la edad. Nadie empieza con personal: todo está en el mercado. Los apellidos inventados ya no coinciden con los reales.
- **La IA en las subastas** (`LocalGameApi.StaffAi.cs`): los equipos de la IA pujan como los jugadores. Por cada puesto que les falta (dos ingenieros, un jefe por departamento, un pit crew) abren subasta por el que más les gusta y pueden pagar (su media, un gusto propio y, si es jefe, que conozca un departamento que aún tienen libre), suben cuando los superan mientras el miembro les compense (unas semanas de su sueldo, más cuanto mejor es) y en su turno de negociar fichan al precio que pide. Se mueven con cada lectura de la liga y responden al momento a la puja de un jugador si ese miembro está entre los que quieren; offline, si sigues primero tras su respuesta, la subasta es tuya en el acto. Antes de la pretemporada se quedan lo que van ganando y llenan lo que les falte con lo que quede libre. Solo avisa (y recarga) la puja que te supera.
- **Especialidades** (`Specialties`): cada jefe de departamento domina uno o varios departamentos (aerodinámica, chasis, motor). En su especialidad rinde +5 en diseño, innovación y fiabilidad; fuera de ella, −10 en diseño e innovación (`ChiefStatsIn`, usado en el desarrollo y en la valoración del departamento). Se ve en las tarjetas («Jefe · Chasis + Aero»), en la ficha, al negociar (el puesto avisa si no es su especialidad) y en el organigrama. La IA pone a cada jefe en un departamento que conoce. La nómina de personal inicial sube a 700 K $/sem para poder fichar a los mejores.

## Minijuego «Cronómetro a ciegas» y subastas de personal

> **Desactivado por feature flag** (`FeatureFlags.BlindTimer`, src/Online/FeatureFlags.cs, `false` por defecto): sin él se puja directamente, una puja igual la gana la más antigua y no sale la práctica del menú. Para activarlo: `true` en la app (y ligas offline) y `FEATURE_BLIND_TIMER=1` en el servidor (Render › Environment).

- **Componente** `BlindTimer` (src/Game/Menu/BlindTimer.cs): pantalla completa, zona de toque casi a pantalla entera. Primer toque arranca, segundo para (los toques de los primeros 0,3 s no cuentan); mientras corre solo "En marcha…" y una animación sin ritmo. Resultado con 3 decimales, diferencia y veredicto (<0,1 s ¡Clavado!, <0,5 s Muy bien, <1 s Aceptable, si no Toca mejorar). Tiempo con `Time.GetTicksUsec()` leído en el propio evento; cuenta el dedo al bajar (no al soltar), clic real y barra espaciadora; vibración corta en el móvil.
- **Con el servidor** `BlindTimerFlow.Play(menu, liga, equipo, negociación)`: toma el objetivo de la negociación, guarda el intento y, si el equipo ya jugó, enseña su resultado. `BlindTimerFlow.Practice` juega sin guardar (Menú › Minijuegos).
- **Datos** (`LocalGameApi.BlindTimer.cs`, en el mismo JSON de la liga): `BlindTimers` (objetivo por negociación, 10 s por defecto, 3–60 s, fijo en cuanto alguien juega) y `BlindTimerAttempts` (jugador, equipo, negociación, ms, diferencia absoluta en ms, fecha, orden). Un intento por equipo y jugador en cada negociación.
- **Id compartido de la negociación**: cada miembro del personal libre tiene un `ContestId` (`staff:{id}:{n}`, `StaffContest`), el mismo para todos los equipos que lo quieren (también viene en la negociación de cada equipo, `StaffNegotiationResponse.ContestId`). Al ficharlo se acaba (n cuenta los fichajes) y, si vuelve a quedar libre, es una negociación nueva. Solo se puede jugar en la negociación vigente de un miembro libre; cualquier otro id se rechaza. `BlindTimerFlow.PlayForStaff(...)` y `StaffNegotiationPriority(liga, miembro)` lo usan directamente.
- **Subastas de personal (como en Top Eleven)** (`LocalGameApi.StaffAuctions.cs`): un miembro libre se gana en subasta y luego se negocia el contrato. Pujas abiertas: todos ven la más alta y de quién es (la tarjeta del mercado enseña puja y tiempo; PUJAR abre la subasta). Mínimo: 4 semanas de lo que pide; cada puja sube un 5 % (10 k como mínimo), igualar la más alta vale. La primera puja abre 12 h; una puja en los últimos 5 min alarga a 5 min. Antes de la primera puja hay que jugar el Cronómetro a ciegas: desempata pujas iguales (y si no, la más antigua). Al terminar, por orden de puja, cada equipo negocia en exclusiva 12 h; el turno pasa si rompe la negociación, no tiene plaza para el rol o no le llega la caja. Tras el último turno negocia cualquiera. Fichar cobra la puja de la caja (si no lo fichas no pagas). Con un solo mánager (offline) la puja gana al momento. La IA no puja. Comprobación en `OpenNegotiation`/`Propose` (`StaffGate`); rutas `GET /leagues/{id}/staff-auctions?leagueTeamId=` y `POST /league-teams/{id}/{teamId}/staff/{staffId}/bid`.
- **Prioridad** `NegotiationPriority(liga, negociación)` / `GET /leagues/{id}/blind-timer/{negotiationId}/priority`: de menor a mayor diferencia; en empate, el que jugó antes.
- Rutas: `GET /leagues/{id}/blind-timer/{negotiationId}?leagueTeamId=`, `PUT` (creador de la liga) para el objetivo, `POST /league-teams/{id}/{teamId}/blind-timer/{negotiationId}` (el mánager del equipo) para el intento.

## Contactos entre coches y dirección de carrera (`Stewards`)

- **Coches sólidos** (`TrafficModel.InLineWidth`): dos coches en paralelo nunca comparten asfalto. Cuando las carrocerías se juntan (de lado, o por detrás en la frenada), `TrafficModel.Touches` avisa una vez por encuentro.
- **Contactos** (`CarSimulator.UpdateIncidents`, `IncidentModel`): solo entre coches que se han juntado en pista. Es más probable en frenada, con pilotos agresivos, en la primera vuelta y con lluvia; entre compañeros, mucho menos. La mayoría son **roces de rueda** (unos 8 por carrera: se separan de un empujón y pierden un par de décimas). Los fuertes (unos 3) dependen de lo rápido que se cierran: un golpe (40 %), un trompo (28 %), daños (20 %: alerón roto, el coche va un 2-3 % más lento hasta cambiar el morro, +6 s en boxes) o fuera (12 %).
- **Se ve** (`CarContactFx`): sacudida, chispas y sonido (`impact.wav`); en los fuertes, además, trozos de carbono, humo y temblor de cámara si sigues a ese coche. El trompo da la vuelta entera, y el alerón delantero queda torcido o se pierde hasta la parada. En directo, cada coche manda su número de contactos y la fuerza del último (dos valores más por coche; una app anterior los ignora).
- **Dirección de carrera**: un toque leve puede quedarse en "anotado"; lo demás se investiga (INV en la clasificación). Tras una o dos vueltas decide según la culpa (agresividad del atacante; menos si el otro se movió en la frenada): incidente de carrera, advertencia (la segunda es 5 s), 5 s por un trompo, 10 s por daños o un abandono. Las penalizaciones se suman en meta y rehacen la clasificación (+5s en la torre).
- **Devolver la posición**: si investigan a tu piloto y el otro va justo detrás, el ingeniero te lo ofrece por radio (DEVOLVER POSICIÓN): le deja pasar y el caso se cierra sin sanción. También avisa del veredicto y si a tu piloto le han dado.

## Estrategia de neumáticos: datos de los libres, pista que evoluciona y ventana ESTRATEGIA

- **El fin de semana de los neumáticos** (`TyreWeekend`, uno para libres, clasificación y carrera): cada circuito gasta más o menos (por su energía en los neumáticos: Silverstone ~1,3, Mónaco ~0,65) y cada fin de semana cada compuesto se desvía hasta ±20 % sin que nadie lo sepa de antemano.
- **Datos de los libres**: las vueltas con cada compuesto enseñan al ingeniero cómo se degrada (completo a las 10 vueltas). Sin datos solo conoce la fama del circuito: estima con un margen amplio (13–23 vueltas); con datos, exacto. Se ve en la tarjeta del garaje (DATOS / DURA), en la pantalla de estrategia y en la ventana ESTRATEGIA.
- **Pista que evoluciona**: cada vuelta deja goma (pista verde: +15 % de desgaste; con goma: −15 %), la lluvia la lava, y el asfalto caliente calienta y gasta más las gomas.
- **Temperatura y precipicio**: fuera de la ventana se pierde hasta un 6 %; apretar con las gomas frías las granula; el desgaste quita un 2 % hasta el límite y pasado el límite viene el precipicio (unos 4 % a mitad, 12 % al final) y la goma se gasta 1,6 veces más rápido.
- **Compuestos**: blando +0,6 % de ritmo y dura el 28 % de la carrera, medio 48 %, duro −1 % y 80 %. Cada uno cae distinto con el desgaste (blando 6,5 %, medio 4,5 %, duro 2,5 % a todo desgaste antes del precipicio): el duro es más lento nuevo pero constante toda la tanda: el duro entra en la estrategia (1 parada M-H en Spa; M-H-H en Barcelona y Silverstone) y el blando sigue en Melbourne.
- **Planificador** (`StrategyPlanner`): planes de hasta dos paradas con la vida que estima el ingeniero, solo con los juegos que quedan, stints de 8 vueltas como mínimo y la regla de dos compuestos; antes de la salida y desde la vuelta actual (`FromHere`), con su ventana de parada.
- **Ventana ESTRATEGIA** (cuarta pestaña): por piloto, la goma que lleva (ventana de temperatura, desgaste, vueltas hasta el precipicio), la ventana de parada, tu plan, los planes desde aquí con USAR, lo que sabe el ingeniero de cada compuesto y los rivales de delante y detrás (UNDERCUT POSIBLE / RIESGO DE UNDERCUT). La radio avisa del undercut, de que el de detrás ha parado y del graining.

## Vueltas de cada Gran Premio

Cada circuito tiene sus vueltas (`TrackDefinition.RaceLaps`): las del GP real de F1 (305 km). Australia 58, Baréin 57, Monza 53, Barcelona 66, Austria 71, Silverstone 52, Spa 44, Madring 57, São Paulo 71, Abu Dabi 58, Austin 56. Las usan la carrera rápida, la liga (en el móvil y en el servidor) y la carrera simulada sin nadie; el Paddock muestra vueltas y kilómetros del próximo GP.

## Neumáticos del fin de semana (como en Motorsport Manager)

Antes de cada Gran Premio cada equipo reparte **10 juegos de seco** entre blando, medio y duro (tarjeta del Próximo Gran Premio en el Paddock › ELEGIR; si no lo tocas vale el del ingeniero, que pone más blandos donde las gomas cuestan de calentar y más duros donde se recalientan). Los de lluvia van aparte (4 intermedios y 3 de lluvia extrema). Código: `Simulation/QualifyingTyres.cs` (`TyreAllocation`), `LeagueRaceSetup.WeekendSets`, `PUT /leagues/{id}/teams/{teamId}/tyres`.

- Libres, clasificación y carrera tiran de los **mismos juegos**: cada tanda se lleva un juego (nuevo o usado, lo eliges en la tarjeta), que vuelve al garaje con su desgaste y sus ciclos de calor. Lo que gastes en libres no lo tendrás el domingo. Las tarjetas muestran cuántos juegos quedan de cada compuesto; sin juegos de uno, no se puede montar.
- En carrera, la salida y cada parada toman un juego de los que quedan (uno nuevo si hay); sin juegos del compuesto pedido se monta el más parecido que quede.
- **Regla de dos compuestos**: en una carrera seca hay que usar al menos dos compuestos de seco distintos, o **+20 s** al final (se reordena la llegada). Los equipos de la IA cambian de compuesto en su parada para cumplirla; tú lo decides en tu estrategia.
- La IA reparte como su ingeniero, a veces con un juego cambiado de sitio. El reparto vale para ese GP; el siguiente vuelve al recomendado hasta que elijas.

## Órdenes de equipo: prioridad entre pilotos

En carrera, la tarjeta de cada piloto tiene el botón **PRIORIDAD**: el piloto con prioridad no tiene que pelear con su compañero. Cuando le alcanza (a menos de 1,2 s, en la misma vuelta), el compañero levanta un 12 %, se aparta de la trazada como con bandera azul y le deja pasar (unos segundos); después no le ataca ni le mete presión. La clasificación muestra "CEDE" mientras deja pasar y el ingeniero lo avisa por radio. Volver a tocar el botón quita la orden. Funciona también en el GP en directo (orden `priority`). Código: `CarSimulator.UpdateBlueFlags`, `TrafficModel`, `RaceEngine.SetPriority`.

## Clasificación: juegos de neumáticos y vuelta de preparación

- En libres y clasificación, la vuelta de salida y la de vuelta a boxes se ruedan un 30 % más lentas que una vuelta al ataque (un 20 % con la preparación agresiva), `CarSimulator.SlowLapPace`.

La clasificación ya no es "elige compuesto y sale" (`QualifyingTyres`, `SessionDirector`):

- **Juegos limitados por coche**: 4 blandos nuevos, 2 blandos usados (de los libres), 1 medio nuevo + 1 usado y 1 duro. Cada intento gasta el juego que montas. Un blando usado es ~0,45 s más lento, y cada ciclo de calor (salir y volver a boxes) le quita un poco de agarre. En la tarjeta del piloto, **NUEVO ×N / USADO** elige qué juego montar.
- **Vuelta de preparación** (botón **SALIDA**): *suave*, *normal* o *agresiva*. Cambia la temperatura con la que llegas a la vuelta lanzada, y la ventana buena depende del circuito (`TrackDefinition.TyreEnergy`). En circuitos que calientan poco la goma, como Madring, conviene calentar fuerte (agresiva). En los que castigan la goma como Silverstone conviene ir suave (~0,5 s), porque si no, el neumático se pasa de temperatura en la vuelta lanzada.
- **Barra de temperatura** en directo durante la tanda, y avisos por radio si las gomas van frías o se pasan.
- **La pista mejora** a lo largo de cada Q. La tarjeta indica cuánto se ganará al final ("PISTA +0,26 s AL FINAL"), cuántos coches hay en pista y cuántos intentos caben, para decidir cuándo salir: tarde se gana agarre, pero hay más tráfico y menos margen.
- La IA reparte sus juegos: si le da tiempo a dos tandas, hace la primera con un blando usado, y elige la preparación correcta el 75 % de las veces.
- **La carrera arranca con los juegos que quedaron** tras la clasificación, con su desgaste.

## Rendimiento en móvil (`GraphicsSettings`)

- **Resolución 3D dinámica**: en el móvil el mundo 3D se dibuja por debajo de la resolución de la pantalla y se reescala con FSR; la interfaz se queda a resolución nativa. La escala se mueve sola según el tiempo de GPU medido (ALTA 70–95 %, MEDIA 60–80 %, BAJA 50–65 %).
- **FPS**: Swappy (frame pacing de Android) activado; por defecto se piden 120 fps en pantallas de 120 Hz. Menú → `FPS: 30/60/90/120`.
- **Calidad**: menú → `GRÁFICOS: ALTA/MEDIA/BAJA` (sombras, distancia de sombra, umbral de LOD). Se guarda en `user://settings.cfg`.
- **Escena**: la vegetación va en multimeshes por celdas de 110 u (se descartan las que no se ven y usan los LOD de malla); hierba, flores y arbustos no proyectan sombra y desaparecen a 150 u; el asfalto y el terreno no proyectan sombra; sombras con 2 cascadas en móvil.
- **HUD**: la torre y las tarjetas se refrescan 10 veces por segundo (las instantáneas llegan a 30); en móvil el lienzo del HUD se escala ×1,12 para que el texto se lea en una pantalla de 6,5".

## Menús y ligas (portado de la web `MotorsportManagerSimulatorv2`)

El juego ahora arranca en `scenes/Main.tscn` con las pantallas de la web: **Inicio** (perfil), **Mis ligas**, **Crear liga**, **Sala de espera** (código de invitación, participantes y selector de escudería) y la **liga**, pensada para el móvil (al estilo de Motorsport Manager Mobile y F1 Clash):

- Una cabecera fina con la caja y el presupuesto de desarrollo siempre a la vista.
- **Scroll táctil** (`TouchScroll`): las listas se arrastran con el dedo desde cualquier sitio, también encima de botones y tarjetas, y siguen un poco por inercia al soltar. Escucha los eventos táctiles (en el ordenador, el ratón emulado como toque). Al empezar a arrastrar, el botón que había debajo se suelta sin pulsarse. Con un diálogo abierto, solo se arrastra lo que hay dentro del diálogo. Al reconstruir una página (tras tocar algo) se conserva la posición del scroll.
- Una barra inferior con seis iconos:
  - **Paddock**: el inicio.
    - **Informe** (`Screens.Report.cs`, `LocalGameApi.Report.cs`): el análisis de los ingenieros después de cada GP, con datos reales de la carrera. Cada coche guarda en el resultado su salida, vuelta rápida, vueltas, adelantamientos (sin contar doblados), errores y sanciones (`RaceEntry.WithStats`, igual en la carrera del jugador, la automática y la en directo).
      - Por coche: salida → llegada (puestos ganados o perdidos), vuelta rápida y su puesto entre todos, % a la mejor, adelantamientos, errores, paradas, puntos y la avería si la hubo.
      - Veredicto (bueno / acorde / flojo) comparando el resultado con el ritmo: nuestra mejor vuelta entre los equipos y el puesto del coche en ese circuito.
      - El coche frente a la parrilla: al guardar el resultado se analiza cada equipo (`RaceAnalysis`, guardado aparte y nunca enviado tal cual) y el informe solo muestra niveles (muy por debajo … muy por encima de la media, en desviaciones de la parrilla), con lo que pesaba cada característica en ese circuito. Los números de los rivales no se ven.
      - Hallazgos por reglas: avería, la mayor debilidad donde más pesaba, el punto fuerte, ritmo frente a resultado, remontadas o caídas de 4+ puestos, 3+ errores, sanciones, diferencia entre compañeros en vuelta rápida y en clasificación.
      - Próximo GP: qué pide sobre todo el siguiente circuito y cómo vamos ahí, con acceso a la Fábrica. Se pueden ver las rondas anteriores de la temporada. Un aviso de Ingeniería llega con cada informe.
      - API: `GET /league-teams/{id}/{teamId}/race-report?round=`.
  - **Coche**: Piezas, Fábrica y Pintura. (La tabla Parrilla, con el ritmo exacto de cada rival, se quitó: el nivel de los demás se descubre en el test, las carreras y el informe post-GP.)
    - **Piezas como garaje** (`CarGarage`, `Screens.CarStage.cs`): el coche en 3D ocupa la pantalla y cada una de sus seis piezas lleva un marcador. El marcador muestra la ganancia y el estado de la pieza, con un color según el desgaste, y sigue a la pieza al girar el coche arrastrando.
    - Arriba a la izquierda se cambia entre el coche 1 y el 2, que muestran su piloto y su ritmo. Abajo a la izquierda están las estadísticas del coche frente a lo que pide el próximo circuito y el riesgo de avería.
    - Al tocar una pieza se desliza un panel a la derecha. Muestra qué estadísticas mejora, la pieza montada con su estado, su fiabilidad y el botón de reparar, la del otro coche, los repuestos del almacén con su diferencia y el botón **MONTAR**. Si esa pieza no se está diseñando, también hay un acceso directo a **NUEVO DISEÑO**, que abre la Fábrica con esa pieza elegida.
    - Sin ninguna pieza tocada, el panel resume las seis piezas montadas, el botón para reparar las gastadas, el almacén y los diseños en curso.
  - **Equipo**: Pilotos y Personal. La subasta no está en la barra: mientras dura es la única pantalla de la liga y, al acabar, desaparece (ver Etapas de la liga).
    - **Pilotos** (`Screens.Drivers.cs`), al estilo del Motorsport Manager pero pensado para el móvil:
      - A la izquierda, un selector con los dos pilotos sobre una foto grande con el mono del equipo (`DriverArt.Portrait`, la misma del HUD de carrera). Debajo van el nombre, el país, la edad, el equipo, la media y las estrellas.
      - A la derecha, un solo tema cada vez, elegido con pestañas y en letra grande:
        - **Habilidades:** barras de 20 segmentos (`SegmentBar`) con el potencial en contorno, y los puntos fuertes y el mejorable.
        - **Temporada:** puesto en el Mundial, puntos, victorias, podios y abandonos, y el resultado de cada GP.
        - **Contrato:** salario por temporada (una quinta parte de su valor) y por carrera, valor de mercado, fichaje, duración e ingeniero de pista.
        - **Coche:** estado medio, riesgo de avería, las seis piezas y un acceso al garaje con ese coche.
    - **Personal:** un organigrama: cada piloto (foto con el color del equipo) con su ingeniero de pista y la química entre ellos y lo que aporta (zona de reglaje, lluvia, ritmo); debajo los tres jefes con su efecto en el desgaste y el pit crew con su parada limpia y su cansancio. Los puestos vacíos abren el Mercado filtrado por ese rol. Cada miembro enseña sus rasgos; el botón **i** abre su ficha (atributos, rasgos explicados, química o tiempo de parada). Debajo, las **decisiones del fin de semana** (ver Personal en pista).
    - **Subasta de pilotos** (`BuildAuctionStage`, solo en la etapa inicial, con un aviso arriba y sin barra inferior):
      - Arriba, una sola barra: la ronda (RONDA 3/4 · nombre, cuatro segmentos de progreso y la cuenta atrás), el presupuesto libre (y lo comprometido en pujas), la ayuda «?» y, en ligas locales, CERRAR RONDA. Debajo, filtros: **En subasta** (por defecto), **Mis pujas**, **En disputa** y **Fichados** (los que no tienen ninguno se ocultan). A la derecha de los filtros, un botón con icono que alterna entre tarjetas y lista (muestra el icono de la otra vista): la lista es una fila fina por piloto (foto pequeña, nombre o código, país · edad, estado y media) para ver toda la subasta de un vistazo; la elección se guarda en el dispositivo (`user://ui_prefs.cfg`).
      - A la izquierda, los pilotos en una rejilla que pone tantas columnas de ~320 px como caben (3 en 4:3 y 16:9, 4 en móviles 20:9): silueta con «?» hasta que se revela y su foto después, nombre o código con la bandera, la media o su horquilla y una sola línea de estado (¡TUYO! / quién lo fichó · importe, DISPUTA importe · equipo, tu puja, o nº de pujas · interés; nada si nadie ha pujado). Los textos largos se recortan con «…» en vez de ensanchar la tarjeta. Las disputas van primero.
      - A la derecha (un 40 % del ancho, entre 560 y 720 px), el piloto elegido con sus habilidades en barras de segmentos (el tramo de la horquilla en contorno, «??» si aún están ocultas) y la puja ahí mismo, sin diálogo: botones − y + grandes, atajos de +1, +2,5 y +5 M $, y **PUJAR** o **SUBIR**, que se desactiva si no te llega el presupuesto.
  - **Mercado** (icono de etiqueta): todo lo que se ficha, pilotos y personal.
    - **Pilotos** (`Screens.DriverMarket.cs`): arriba, las ofertas recibidas (**ACEPTAR** / **RECHAZAR**) y las tuyas con su estado (**RETIRAR** mientras esperan). Debajo hay dos pestañas: **Agentes libres**, cada uno con su media, potencial, edad, fichaje y sueldo, y el botón **FICHAR**; y **Otros equipos**, con su precio (lo que pide la IA, o «equipo de un jugador») y el botón **OFERTA**, que abre un diálogo con − / + y atajos. Si tienes los dos asientos ocupados, un diálogo pregunta quién sale y cuánto cuesta su rescisión.
    - **Personal** (`BuildMarket`, `Screens.Staff.cs`): filtros por rol con su número (Todos, Ingenieros, Jefes, Pit crew), **Solo libres** (activo por defecto; quitado, salen los de los rivales atenuados) y el botón de icono tarjetas/lista (se guarda en el dispositivo). Tarjetas en tantas columnas de ~520 px como caben, o una fila fina por miembro. Cada uno muestra iniciales, nombre, rol · país · edad, media y estrellas, su estado en dos líneas cortas (subasta: «Desde X» y lo que pide; puja más alta y de quién y cuánto falta; turno de negociación; o quién lo tiene) y un solo botón (**PUJAR**, **NEGOCIAR** en tu turno, **TURNOS**). Tocar la tarjeta abre todo lo demás (habilidades, química, rasgos).
  - **Campeonato**: Calendario, Clasificación y Reglamento.
    - **Calendario:** una tira horizontal de Grandes Premios, centrada en el siguiente, con un punto de progreso por ronda. Cada tarjeta lleva la fecha de juego, el país, el trazado del circuito y el ganador con lo que sumó tu equipo, o **CORRER** cuando el GP está abierto.
    - **Clasificación:** a la izquierda, los tres primeros con su retrato (o el coche de su equipo en constructores); a la derecha, la tabla completa con la diferencia con el líder, que se desplaza sola.
    - **Reglamento:** la era en vigor con la barra coche/piloto, las temporadas de la era, el tope de gasto, el dinero de desarrollo y el coste de las piezas, y las barras de lo que premian los circuitos y de cómo rinde cada departamento. Durante la votación, las eras candidatas aparecen lado a lado con su barra de votos. Debajo, lo que no cambia con la era: los puntos, los neumáticos del fin de semana y cómo es la temporada (`SportingRules`).
  - **Sede**: Instalaciones, Patrocinios, Finanzas y Junta.
    - **Patrocinios** (`BuildSponsorStage`): el coche con una etiqueta en cada hueco; al tocarla, la ficha de la derecha enseña su contrato o sus ofertas. El proveedor de combustible está en la misma ficha. Usa la misma vista que Coche › Piezas (`CarGarage`): las etiquetas no se pisan ni se meten bajo la ficha, y el coche se centra en el espacio libre.
    - **Finanzas:** la caja carrera a carrera (`BalanceChart`), las nóminas, de dónde viene y en qué se va el dinero de la temporada, y la cuenta de cada carrera al tocarla.
- La liga tiene su propia cabecera de una fila (nombre, temporada, estado, equipo, caja, desarrollo y MENÚ); la del resto de menús se oculta. Pretemporada desaparece de las pestañas al empezar la temporada, e Informe no sale hasta la primera carrera.
- Ningún texto de los menús baja de 16 px de lienzo (`Ui.MinText`), y las etiquetas llevan un poco de aire arriba y abajo porque las fuentes Formula1 no lo traen.
- Las secciones con varias páginas las muestran como pestañas arriba, en lugar de apilarlo todo.
- El **Paddock** es como el centro de operaciones del modo Mi Equipo de los F1 de Codemasters:
  - El coche de tu equipo gira en una plataforma en un estudio, con los colores del equipo en la pared y el anillo.
  - A la izquierda, la tarjeta del día, con la fecha de hoy (día de juego y día de la semana real). Sirve para avanzar un día en local o, en día de carrera, para entrar con **IR AL GRAN PREMIO**. Debajo, los próximos días.
  - Abajo a la izquierda, el **próximo Gran Premio** con su fecha, el código del país y el trazado.
  - A la derecha, los avisos como banners que llevan a su página, y el resumen de la última carrera.
- **Calendario en tiempo real** (`LeagueSchedule`, `LocalGameApi.Time`): un día real es un día de la liga. El día en que empieza la liga es el 1 de enero de la temporada, el siguiente el 2 de enero, y así.
  - **Al crear la liga**, el creador elige:
    - Los días de la semana con Gran Premio (uno o varios).
    - La hora de la carrera, en directo para todos.
    - Cuántos días duran la subasta de pilotos (una ronda por día) y el mercado de personal (la pretemporada siempre dura cinco días).
  - **Con los días pasan las cosas solas:**
    - Las fases cambian cuando toca.
    - Los diseños tardan en fabricarse 5, 9 o 14 días según el enfoque, y las obras una semana por nivel.
    - Cada miércoles hay acto de patrocinador (300 K por equipo) y cada lunes se paga la nómina del personal.
    - Las fábricas de la IA trabajan a diario.
    - Un GP que nadie ha corrido se simula al día siguiente con la IA llevando a todos los equipos.
    - Tras la última carrera vienen 3 días de parón y la temporada siguiente empieza sola.
  - La liga se pone al día con cada consulta: procesa todos los días pendientes desde la última vez.
  - En las ligas locales (y en las pruebas) se puede **avanzar un día** a mano, nunca dejando atrás un GP pendiente de hoy. El reloj se puede inyectar (`LocalGameApi.Clock`).
  - En una liga online, el GP se abre a su hora. En las locales se puede correr en cualquier momento del día de carrera.
  - Endpoints: `GET /leagues/{id}/timeline` y `POST /leagues/{id}/time/advance`. Este último solo existe en local: en línea el tiempo lo lleva el servidor.

Usa los recursos de la web: las fuentes Formula1 (Regular/Bold para el texto y Wide para los títulos; si faltan, se usa Titillium), el logo y las fotos de las tarjetas de inicio, en `assets/fonts/f1` y `assets/ui`.

Está preparado para ser online:

- `src/Online/Contracts.cs`: los mismos DTO que `src/models` de la web (JSON en camelCase, envoltorio `{ isSuccess, value, error }`).
- `IGameApi`: un método por endpoint de `src/shared/api` de la web. `HttpGameApi` usa exactamente esas rutas (`/leagues`, `/league-teams/{leagueId}/{leagueTeamId}/...`, `/leagues/{id}/driver-auctions`...).
- `LocalGameApi`: el servidor dentro del móvil mientras Supabase está apagado. Aplica las mismas reglas y guarda todo en `user://league_server.json`. Lo que online harían el resto de managers y el reloj del servidor (rellenar plazas, cerrar rondas de subasta, pasar de fase) se hace con `ILocalServerControls`, que solo aparece con el servidor local.
- `ILeagueRealtime`: eventos de la liga (`ParticipantJoined`, `DriverBidPlaced`, `DriverAuctionRoundChanged`...), los mismos que el WebSocket `/ws/leagues/{id}`.
- **Inicio de sesión** (`IAuthService`):
  - **Con Google** (`SupabaseAuthService`): juegas online con el servidor de Render (`HttpGameApi` y el WebSocket `WebSocketRealtime`). El juego abre en el navegador `/auth/start` del servidor, que pasa a Google por Supabase y vuelve a `/auth/callback` del servidor. El juego pregunta cada 2 s al servidor (`/auth/poll`) hasta que llega el código y lo cambia él mismo por la sesión (flujo PKCE: el servidor no puede usar el código sin el verificador, que solo tiene el juego). Así funciona aunque Android congele el juego mientras el navegador está abierto. La sesión se guarda en `user://server.cfg` y el token se renueva solo antes de caducar.
  - **En Android, sin salir del juego**: con el plugin `addons/google_sign_in` sale la ventana de cuentas del móvil (Credential Manager). Android da un ID token de Google y el juego lo cambia por la sesión en Supabase (`grant_type=id_token`, con nonce). Si el plugin no está o falta el ID de cliente, se usa el navegador como en el PC. Para activarlo:
    1. **Google Cloud** (el proyecto del proveedor de Google de Supabase): crea un cliente OAuth de tipo **Android** con el paquete `com.sailex.demoracing` y la huella SHA-1 del keystore con el que firmas (`keytool -list -v -keystore <keystore>`; uno por keystore, debug y release). No hay que copiar nada de él.
    2. Pon el ID del cliente **Web** (el que tiene Supabase en Authentication → Providers → Google) en `GameServices.DefaultGoogleWebClientId`, o en `user://server.cfg` como `[server] google_web_client_id="…"`.
    3. Compila el plugin una vez: en `addons/google_sign_in/android`, `gradlew assembleRelease` (con el SDK de Android en `ANDROID_HOME` o en `local.properties`, y JDK 17). Deja `addons/google_sign_in/bin/GoogleSignIn-release.aar`.
    4. En Godot: Proyecto → Instalar plantilla de compilación de Android, y en el preset de Android activa **Use Gradle Build**. El plugin del editor (activado en `project.godot`) añade el `.aar` y sus librerías al exportar.
  - **Sin conexión** (`LocalAuthService`): eliges un nombre y juegas con el servidor local. El id de usuario se guarda en `user://server.cfg`.
  - El juego recuerda con cuál entraste la última vez. En Supabase, Authentication → URL Configuration → Redirect URLs tiene que incluir `https://demo-racing-league-server.onrender.com/auth/callback`.
- Las direcciones del servidor y de Supabase vienen de serie (`GameServices.Default*`). Para usar otras, en `user://server.cfg`: `[server] api_url="…"`, `supabase_url="…"` y `supabase_key="…"`.

### Fin de temporada (celebración y premios)

Tras el último GP, la primera vez que el manager entra en la liga se abren tres páginas (`src/Game/Menu/Screens.SeasonEnd.cs`), con la cabecera, las pestañas y las tarjetas del resto de la liga pero sin la barra de abajo: el campeón de pilotos (su retrato sobre el color de su equipo, con confeti, sus números, su bonus, el resto del podio y dónde acabaron los tuyos), el de constructores (su coche en 3D en la plataforma, su premio, el podio y tu equipo) y los premios (tu temporada y lo que pedía la junta, los bonus de pilotos para la siguiente y la tabla con el premio de cada equipo). Mientras están abiertas no salta ninguna otra presentación. Acaba en la ventana de contratos, y «SALTAR» las cierra. Se recuerda por liga y temporada en `user://tutorials.cfg`, y Campeonato › Clasificación tiene el botón «PREMIOS DE LA TEMPORADA» para volver a verla. El premio de constructores se cobra justo tras el último GP (`PrizesPaidSeason`), así que ya cuenta en la ventana de contratos.

### Pilotos desde el backend (`RosterSource`)

Los pilotos reales salen de la API (`https://aaafastify.vercel.app/api/v1/drivers`). Se descargan una vez y se guardan en caché 12 horas: en el juego en `user://roster_cache.json` y en el servidor en `ROSTER_CACHE` (por defecto, la carpeta temporal). Cuando caduca, se vuelve a descargar: el juego al arrancar y el servidor en su comprobación de cada hora. Sin conexión se usa la caché aunque esté caducada, y sin caché el `data/drivers.json` del juego. Del fichero también se toma el `seasonBonus` de los pilotos que no lo traigan de la API.

- **Ligas nuevas:** los 22 mejores van a los coches y el resto, todos, entran como agentes libres.
- **Ligas en marcha:** cada piloto nuevo de la API entra en todas las ligas ya empezadas como agente libre (`LocalGameApi.SyncRoster`), con un aviso a cada manager. Los pilotos que ya estaban en una liga no cambian: evolucionan dentro de ella.
- **Variables del servidor:** `ROSTER_URL` (otra API), `ROSTER_CACHE` y `ROSTER_FILE` (el fichero de respaldo). En el juego, `server/roster_url` en la configuración.

### Contratos de pilotos (ventana al acabar la temporada)

Como en Motorsport Manager. Código: `src/Online/LocalGameApi.Contracts.cs` y `src/Game/Menu/Screens.DriverMarket.cs` (Mercado › Pilotos).

- **Contrato:** cada piloto con asiento tiene salario, hasta qué temporada (`ContractUntil`) y papel (`Role`: nº 1 o nº 2). Los de la subasta inicial salen con 1 a 3 temporadas; los agentes libres fichados en temporada, hasta final de esa temporada. Las ligas guardadas antes reciben uno (esta temporada o la siguiente) al cargar.
- **Durante la temporada** solo se fichan agentes libres (al momento, con su fichaje). Los pilotos con contrato no se pueden comprar.
- **Ventana de contratos:** se abre tras el último GP y dura `ContractDays` días (5 por defecto, configurable al crear la liga). Se puede renovar a los propios que acaban contrato y hacer ofertas (salario, 1–3 temporadas, papel) a cualquiera: sin coste a los que acaban contrato o están libres, pagando la cláusula (1,5 × valor de mercado) a los que siguen con contrato. Con los dos asientos ocupados para la temporada siguiente hay que elegir quién deja su sitio (indemnización: media temporada de salario).
- **Decisión:** cada medianoche, cada piloto mira sus ofertas (las hechas ese día esperan a la siguiente) y firma la de mejor puntuación si llega a 70 sobre 100 (`LocalGameApi.OfferScore`: salario frente a lo que pide, duración, papel y atractivo del equipo por su puesto en constructores). Los demás reciben un aviso: perdida o rechazada, diciendo lo que pedía.
- **Al cerrar:** quien acababa contrato o había rescindido y no ha firmado deja su equipo; los asientos vacíos los ocupan los mejores libres con contrato de una temporada. La IA renueva a los que quiere conservar y hace una oferta al día por el mejor piloto que pueda pagar.
- **Petición de subida:** tras un GP (desde el 3.º y sin contar los dos últimos), un piloto con contrato más allá de esta temporada que cobra claramente menos de lo que vale puede pedir una subida (una vez por temporada). Llega como mensaje `raise` y se negocia ahí (salario, hasta qué temporada, papel), con 3 intentos de paciencia. Si se llega a un acuerdo, el contrato nuevo vale al momento; si no hay acuerdo, se rechaza o se acaba el plazo, rescinde (`Leaving`) y en la ventana está libre para cualquiera.
- **Bonus de temporada:** tras el último GP, el campeón gana +2 en todas sus estadísticas para toda la temporada siguiente, el 2.º y el 3.º +1, y el mejor joven (23 años o menos) fuera del podio +1 (`SeasonBonus`, aparte de la forma: no tiene tope ni baja tras cada carrera). Para la primera temporada de una liga sale del roster: campo `seasonBonus` (0–3) de cada piloto en `data/drivers.json` o en la API. El servidor online carga el mismo `data/drivers.json`, así que las ligas online nuevas también usan los pilotos reales.
- **Avisos:** a falta de dos GP (quién acaba contrato), al abrir y al cerrar la ventana, y por cada oferta firmada, perdida o rechazada.

### Mensajes del equipo (antes y después de cada GP)

Como en Motorsport Manager: dos días antes de cada Gran Premio y al día siguiente, alguien del equipo (un piloto, el ingeniero de carrera, un jefe, los mecánicos, un patrocinador) plantea una situación con 2–3 opciones. Llegan como mucho dos por equipo cada vez. Código: `src/Online/LocalGameApi.Messages.cs` y `src/Game/Menu/Screens.Messages.cs`.

- **Efectos:** `form` (puntos de forma de un piloto, su compañero o los dos en una habilidad), `money`, `repair` (la pieza de la que habla, como nueva) y `design` (los diseños en marcha de la fábrica llegan `amount` días antes, nunca por debajo de un día). Cada opción los muestra en el botón.
- **Forma:** es el `Form` de cada piloto (puntos encima de cada habilidad). Tope ±5 por habilidad, vuelve 1 punto hacia 0 después de cada carrera, y en carrera cuenta junto a lo entrenado (`LocalGameApi.RaceAdjustments`).
- **Plazos:** los de antes del GP caducan a la hora de salida; los de después, al día siguiente. Sin respuesta se aplica la opción por defecto (también al entrar al GP con «Salir sin decidir»). Los equipos de la IA contestan en el momento.
- **Plantillas:** en Supabase, tabla `public.team_event_templates` (RLS: lectura para todos, escritura solo con la clave de servicio). El servidor las vuelve a leer cada 5 minutos, así que un mensaje nuevo o un cambio de texto, cifras o condición no necesita desplegar. El juego lleva una copia para las ligas sin conexión (`src/Online/EventTemplates.Default.cs`), que se genera junto con `tools/events/seed.sql` desde `tools/events/templates.py`.
- **Condiciones disponibles** (`trigger`): `always`, `behind_teammate`, `worn_part`, `has_sponsor`, `no_points_streak` (antes del GP); `retired`, `podium`, `teammates_close`, `no_points` (después) y, del informe post-GP, `weak_stat` (la peor característica frente a la parrilla donde el circuito pesaba ≥ 20 %; texto `{stat}`), `beaten_quali` (5+ puestos peor en la salida que el compañero; `{position}` = su salida), `many_mistakes` (3+ errores; `{position}` = cuántos), `comeback` (5+ puestos ganados; `{position}` = cuántos) y `pace_wasted` (el ritmo del equipo daba para 4+ puestos más; `{position}` = su puesto en vuelta rápida). Una condición o un tipo de efecto nuevos sí necesitan código.
- **Textos:** pueden usar `{driver}`, `{teammate}`, `{track}`, `{part}`, `{condition}`, `{sponsor}`, `{position}` y `{stat}`.
- **Cómo se ven** (`Screens.Mail.cs`): cada mensaje abierto lleva un titular con el color y la imagen de lo que trata (el piloto, la pieza, el edificio de la sede en 3D con `HqPlotView`, el logo del patrocinador, el circuito) y, debajo, la noticia en tarjetas: pilotos que se retiran o llegan, resultado de los dos coches y podio, lo que gana una pieza frente a lo previsto, lo que da el nuevo nivel de una instalación… Las opciones van una al lado de otra con sus efectos. Todo sale del propio mensaje y de los datos de la liga, así que los mensajes ya recibidos se ven igual. La lista y el mensaje se desplazan por separado.
- **Avisos:** en la misma bandeja, sin nada que decidir (`Notice`): cuando sale una pieza de fábrica, acaban unas obras de la sede o termina un contrato de patrocinio. Llevan un botón a la pantalla que toca (`Link`: `cars`, `facilities`, `sponsors`), cuentan en el badge del Paddock hasta que se abren y se marcan leídos con la misma ruta de contestar. Se guardan los 40 últimos por equipo; la IA no recibe.

### Servidor online (`server/GameServer`)

El servidor de las ligas online. Es un ASP.NET Core (.NET 8, sin paquetes NuGet) que compila las mismas reglas que el móvil (`src/Simulation`, `src/Domain` y `src/Online`) y las sirve con las rutas de `HttpGameApi`, así que no hay una segunda copia de la lógica.

- **Estado:** el mismo documento JSON que `user://league_server.json`, guardado en la tabla de Supabase `public.game_server_state` (con RLS y sin políticas: solo el servidor, con la clave de servicio, lo lee y lo escribe). Sin la clave de servicio usa un archivo (`STATE_FILE`).
- **Sesión:** cada petición lleva el token de Supabase Auth (`Authorization: Bearer`, o `?access_token=` en el WebSocket). El servidor pregunta a Supabase de quién es (`GET /auth/v1/user`) y lo guarda 5 minutos. El id de usuario manda: al crear una liga eres el creador, al unirte o elegir equipo lo haces para ti.
- **Permisos:** lo que toca a un equipo (pujas, personal, patrocinadores, mercado, desarrollo, voto de era...) solo lo puede hacer su mánager. Empezar la liga y generar subastas o personal, solo el creador.
- **Tiempo:** el reloj va en hora de España (`LEAGUE_TIME_ZONE`) y cada minuto pone al día todas las ligas, aunque nadie abra el juego. `POST /leagues/{id}/time/advance` y `POST /leagues/{id}/races` no existen online (salvo en las ligas de pruebas): el tiempo y los resultados son del servidor (un GP que nadie ha corrido lo simula al día siguiente; el GP en directo viene después).
- **Día de carrera:** el GP es a la hora de la liga para todos. 10 minutos antes se abre la **sala previa** (`GET /leagues/{id}/race-lobby`, `POST /league-teams/{id}/{teamId}/race-lobby` cada 10 s para seguir dentro y marcar «listo»; el WebSocket avisa con `RaceLobbyChanged`). En el juego se abre sola si estás en la liga, y desde la tarjeta del Paddock, como una página más de la liga (`Screens.RaceLobby.cs`, encima de las demás con `MainMenu.AddPage`): el GP con su circuito, lo que pide y la cuenta atrás; tus pilotos, el objetivo de patrocinio y las decisiones pendientes; y los managers con quién está listo. Un solo botón: «Estoy listo» y, desde la salida, «Ir al Gran Premio». A cero, la carrera sale para los que están dentro. Las radios de equipo van en el mismo frame para todos, pero cada juego solo enseña las de sus coches (`RemoteRace`).
- **GP en directo:** a la hora de salida el servidor corre un único fin de semana para toda la liga (`LocalGameApi.Live`): libres (unos 13 min), clasificación (unos 8 min, con 20 s entre rondas) y carrera (unos 15 min) a x1, sin acelerar, sin pausas, con 30 s antes de la clasificación y 45 s para elegir estrategia antes de los semáforos. Cada manager conduce sus coches mientras esté en el GP; los de los demás los lleva la IA. El **relevo** es inmediato y en cualquier sesión (`LocalGameApi.Live.SetPresent` → `RaceEngine.SetManagerPresent`): a los 45 s sin noticias suyas (sin cobertura, juego cerrado) la IA coge sus coches: los saca a pista en libres y clasificación, y en carrera sigue el plan de paradas que dejó y reacciona a la lluvia. En cuanto vuelve, o si llega tarde, son suyos otra vez, en modo normal. Dirección de carrera avisa a todos. Manda el estado por el WebSocket (`LiveFrame`, 10 por segundo: dónde va cada coche; cada 4 s también el estado completo y las órdenes de cada manager, ~35 KB/s por manager) y recibe las órdenes por `POST /league-teams/{id}/{teamId}/live` (también un aviso cada 10 s de que sigues ahí). Al acabar guarda un único resultado. Si a la hora de salida no hay nadie en la sala, la IA corre el GP al momento. En el móvil, `RemoteRace` reproduce los fotogramas 7 ticks por detrás (interpolando) y la escena de carrera lo pinta como una carrera suya (`IRaceSession`), sin pausa, velocidad ni simular. `GET /leagues/{id}/live` da el último estado completo para entrar a mitad.
- **Ligas de pruebas:** al crear una liga online se puede elegir «De pruebas» (`TestMode`; el servidor las permite salvo con `TEST_LEAGUES=0`). Su creador puede avanzar días, cerrar la ronda de la subasta (`POST /leagues/{id}/test/auction-round`), adelantar el próximo GP a dentro de 2 minutos (`POST /leagues/{id}/test/race-soon`, la sala previa se abre al momento) y mandar el resultado desde su móvil. El resto de managers juega igual que en una liga normal.
- **Inicio de sesión con Google:** `/auth/start`, `/auth/callback` y `/auth/poll` pasan el código de Google del navegador al juego (`AuthRelay`). La dirección pública del servidor va en `PUBLIC_URL`.
- **Tiempo real:** `/ws/leagues/{id}`, solo para los jugadores de la liga, con los mismos mensajes que `LocalGameApi.Published`.
- **Despliegue:** en Render, como servicio Docker con `server/Dockerfile` (contexto: la raíz del repo; `.dockerignore` deja fuera todo menos el código del servidor y las reglas). Se vuelve a desplegar con cada push a `main`.
- **Configuración:** `SUPABASE_URL`, `SUPABASE_ANON_KEY`, `SUPABASE_SERVICE_ROLE_KEY`, `PORT` (8080). Para probar en local: `AUTH_DEV=1 dotnet run` y la cabecera `X-Dev-User: <id>` en lugar del token. Nunca con `AUTH_DEV` en producción.

Reglas del servidor local: el repo de la API todavía no tiene personal ni subastas, así que estas reglas están aquí y habrá que llevarlas al backend.

- **Equipos**: los 11 de la parrilla, todos iguales al empezar la liga: el mismo coche (`LeagueTeamResponse.CarPerformance` = 1, que la carrera aplica con `Teams.CarOverride`) y el mismo dinero: 45 M de fichajes, 30 M de nómina de pilotos por temporada, 650 K de nómina de personal por semana, 60 M de desarrollo y 15 M de caja. Lo que los separa son los pilotos y el personal que fichen y lo que ganen con los resultados. Las carreras rápidas (fuera de liga) mantienen los coches de la parrilla real.
- **Personal**: un catálogo fijo de 72 miembros (24 ingenieros de pista, 24 jefes de departamento y 24 de pit crew). La media se calcula con los mismos pesos que `getStaffOverall` de la web, y el salario sugerido es media × 1.000 por semana. Plazas: 2 ingenieros (uno por piloto), 3 jefes (Aero, Chasis y Motor) y 1 pit crew. Los equipos de la IA empiezan con un miembro de cada rol.
- **Personal en pista** (`Simulation/CarCrew.cs`, `Online/LocalGameApi.Crew.cs`, `Online/StaffTraits.cs`): el personal cuenta en la carrera, igual en el móvil, en las carreras automáticas y en el GP en directo del servidor (`LeagueCarResponse.Crew`).
  - **Ingeniero de pista** (uno por piloto): la *puesta a punto* estrecha la zona verde del reglaje en los libres (0,85x con el mejor, 1,15x con el peor, sumado al feedback del piloto) y ayuda al ingeniero de la IA a acertar antes; la *estrategia* adelanta o retrasa la llamada a boxes por la lluvia; la **química** con su piloto crece carrera a carrera (llena a las 10) y da hasta +0,3 % de ritmo. Si cambias al ingeniero de piloto, empieza de cero.
  - **Pit crew**: el tiempo parado sale de la *velocidad* (unos 1,9–3,3 s en vez de 2,8 s fijos); la *consistencia* decide las paradas lentas (+1–3 s) y la *compostura* las desastrosas (+5–9 s, más con un rival cerca); el *trabajo en equipo*, lo que espera el segundo coche en una doble parada. Las paradas salen en Dirección de carrera con su tiempo. Sin pit crew o sin ingeniero corre un sustituto flojo (35).
  - **Jefes de departamento**: la *fiabilidad* hace que las piezas de su departamento se desgasten menos en cada carrera (0,75x–1,3x; sin jefe, 1,35x) y con un jefe de *liderazgo* 80 o más la fábrica lleva un diseño más a la vez.
  - **Rasgos**: 1 o 2 por persona (más o menos la mitad no tiene), fijos y algunos malos. Ingenieros: Afinador, Mago de la lluvia, Motivador, Testarudo. Pit crew: Manos rápidas, Infalible, Incansable, Nervios. Jefes: Cuidadoso, Ambicioso (+1 diseño), Visionario, Derrochador (+20 % en sus diseños).
  - **Decisiones del fin de semana** (`PUT /leagues/{id}/teams/{teamId}/weekend-plan`): el pit crew **entrena** (más rápido el domingo, +30 % de cansancio), va **normal** (−15 %) o **descansa** (algo más lento, −45 %); cansado, para más lento y falla más. Los jefes trabajan en el **coche actual** o, cuando se conoce, en la **próxima era**: tras cada carrera suman 1,5 M de trabajo de transición gratis a su departamento (por liderazgo / 50; ×1,5 si es Visionario) pero los diseños actuales van a mitad de velocidad. La IA descansa a un equipo cansado, entrena de vez en cuando y, si es ambiciosa, pasa a la próxima era en el último tercio de la temporada.
- **Negociación**: el miembro espera entre el 95 y el 125 % del salario sugerido, un número de temporadas y un puesto concretos. La nota va sobre 100:
  - Salario: hasta 70 puntos. Vale 0 si ofreces el 70 % de lo que espera o menos, y 70 si llegas al 100 %.
  - Temporadas: 15 puntos si aciertas, 8 si te desvías en una.
  - Puesto: 15 puntos si es el que prefiere, 5 si no.

  Firma con 80 o más. Tiene 3 de paciencia: cada oferta rechazada le quita uno y, al llegar a cero, rompe las negociaciones contigo. Despedir a alguien libera su salario, pero ese miembro ya no vuelve a negociar contigo.
- **Etapas de la liga**: la liga arranca sola cuando todos los jugadores se han unido y han elegido equipo (`TryAutoStart`, también al rellenar con bots). Empieza por la **subasta de pilotos**, que es lo único que se ve: todos parten igual (mismo coche, mismo dinero, ningún piloto). Cuatro rondas de pujas a ciegas; al cerrar cada una, el piloto por el que solo pujó un equipo se lo lleva ese equipo. Si pujaron dos o más queda **en disputa**: la puja más alta y de quién es se hacen públicas y la siguiente ronda solo vale superarla (el que va primero no puede pujar contra sí mismo). La más alta es en vivo: al superarla pasa a ser tuya al momento y el superado recibe un aviso y puede responder en la misma ronda. Si en toda una ronda nadie la supera, se lo queda; si la superan, sigue en disputa otra ronda. Al cerrar la ronda 4 las disputas abiertas se resuelven a la puja más alta. La IA también sube en sus disputas si el piloto aún le compensa (`AwardBids`, `LocalGameApi.Auctions.cs`). Al resolverse, lo que sobre del presupuesto de fichajes pasa a la caja y la subasta no vuelve en ninguna temporada. Desde entonces los pilotos se mueven en el **mercado de fichajes**.
- **Subastas**: los 22 pilotos de la parrilla y 12 agentes libres (`Drivers.Reserves`: los siguientes mejores del roster, o generados por debajo de la parrilla) salen a subasta anónimos, en 4 rondas (Descubrimiento, Investigación, Evaluación y Resolución). Cada ronda revela más: en la primera solo ves el código del piloto; en la segunda, la nacionalidad, la edad, una horquilla de la media y tres atributos; después todos los atributos en horquilla y, al final, el nombre.
  - La puja mínima va del 25 % del valor de mercado en la primera ronda al 80 % en la última. Para subir tu propia puja tienes que añadir al menos 500 K, y la suma de tus pujas no puede pasar del presupuesto de fichajes.
  - Al cerrar cada ronda pujan los equipos de la IA.
  - Al resolver, cada piloto va a la puja más alta de un equipo que aún tenga plaza y dinero. El precio sale del presupuesto de fichajes y una quinta parte de su valor pasa a la nómina de pilotos. Los asientos que queden vacíos se cubren gratis con los pilotos no vendidos, y los demás no vendidos quedan como agentes libres.
- **Mercado de fichajes** (`LocalGameApi.Transfers.cs`), abierto desde la negociación de personal hasta el fin de temporada:
  - **Agentes libres:** se fichan al momento pagando un 25 % de su valor. Su sueldo es una quinta parte del valor.
  - **Pilotos de otros equipos:** se compran con una oferta. Un equipo de la IA acepta si llegas a lo que pide (1,6 veces el valor por su mejor piloto, 1,3 por el otro) y, si no, te dice su precio; después ficha a un agente libre para el asiento. Otro jugador recibe la oferta y la acepta o la rechaza. Las ofertas caducan en la próxima carrera.
  - Con los dos asientos ocupados eliges quién sale: pasa a agente libre, dejas de pagar su sueldo y su rescisión cuesta la mitad. El fichaje entra en su coche.
  - Un piloto que acaba de cambiar de equipo no puede volver a moverse hasta la siguiente carrera. Un asiento vacío lo ocupa el mejor agente libre el día de la carrera, sin coste de fichaje.
- **Carrera**: `Drivers.UseLineup` sienta la parrilla según la liga, y `Drivers.KeyOf` es el id estable de cada piloto.

### Sonido del motor

`EngineSound` (uno por coche, un solo reproductor 3D) mezcla tres bucles de 2,4 s según vueltas y gas: a fondo con pocas
vueltas, a fondo con muchas y sin gas (borboteo y petardeo). Lleva una caja de ocho marchas: corte y chasquido al subir,
golpe de gas y detonaciones al reducir (solo en los coches cercanos). Cada coche va afinado un poco distinto. Los bucles
salen de `tools/make_engine.py`: la grabación de `tools/sounds_src` con el tono enderezado, sobre un V6 generado
explosión a explosión. Un limitador en la salida evita que motores, público y megafonía saturen juntos.

### Música y sonidos del menú

Suena `menu_music_telemetria.ogg` («Telemetría»), que hace `tools/make_menu_music_pieces.py`: un bucle electrónico de
160 s a 108 BPM en la menor, con una secuencia que se abre y se cierra, pad cálido, bombo suave, piano eléctrico grabado
([jRhodes3d](https://github.com/sfzinstruments/jlearman.jRhodes3d)) y algo de cuerda
([VSCO 2 CE](https://github.com/sgossner/VSCO-2-CE), CC0). El mismo script tiene otras dos piezas, «paddock» (relajada) y
«parrilla» (cuerdas rápidas y trompas), y `tools/make_menu_music_v2.py` es el taller que usan (muestras, sala, máster) y una
versión orquestal descartada por épica. Las muestras no están en el repo, solo la música terminada. Todo se coloca en
círculo, así que el bucle no tiene corte.

**Volver a la música anterior:** en `MenuAudio`, `Track = "menu_music"`. El archivo sigue en el juego al mismo volumen.

La anterior es toda sintetizada (numpy + scipy, ffmpeg para el `.ogg`): `tools/make_menu_music.py` hace `menu_music.ogg`, un
bucle épico de 120 s a 96 BPM en sol menor (Sol m – Mi♭ – Si♭ – Fa), al estilo de la banda sonora de Motorsport Manager (coro y cuerdas,
ostinato de cuerdas graves, golpes cinematográficos, metales que crecen en los cambios de acorde y un tema de
trompa suave que solo entra en el final; intro → build → drive → tema → break → final → outro). El outro vuelve exactamente a la textura de la
intro, la progresión acaba en Fa, que vuelve a Sol menor y la cola de reverb se suma al principio, así que el corte del
bucle no se nota. `tools/make_menu_audio.py` hace `ui_click/tab/confirm/back/error/notify.wav`, los sonidos de
interfaz. `MenuAudio` (lo crea `MainMenu`) pone la
música con un fundido y engancha solo cada botón que aparece: los chips y pestañas suenan más suaves, las
acciones principales confirman, los «‹» vuelven atrás, los avisos suenan y los errores zumban. En la cabecera,
**MÚSICA** y **SONIDO** se apagan y encienden por separado (se guarda en `user://audio.cfg`).

### Temporada: calendario, puntos y dinero por carrera

- **Calendario**: al crear la liga eliges qué Grandes Premios se corren (todos marcados por defecto, mínimo uno). Las rondas siguen siempre el orden del campeonato real (`LeagueCalendar`): Baréin, Barcelona, Austria, Gran Bretaña, Bélgica, Italia (Monza), España (Madring), Estados Unidos (Austin), São Paulo y Abu Dabi. Las ligas guardadas antes de esto corren el calendario completo.
- **Correr una ronda**: en temporada, el Resumen y el Calendario tienen **CORRER RONDA N**, que abre el fin de semana en el circuito de esa ronda. Al caer la bandera a cuadros el resultado se envía a la liga (`POST /leagues/{id}/races`) y el podio muestra tus puntos, ingresos, gastos y la caja; **VOLVER A LA LIGA** te devuelve al menú. En pretemporada hay un **TEST DE PRETEMPORADA** que no puntúa. La última ronda cierra la liga.
- **Puntos**: 25-18-15-12-10-8-6-4-2-1 del 1º al 10º, como en la F1 actual (sin punto por vuelta rápida desde 2025). Los abandonos no puntúan. Empates en la clasificación: victorias, podios y mejor resultado. Las páginas **Calendario** y **Clasificación** (pilotos y constructores) ya están activas.
- **Dinero por carrera** (`RaceEconomy`), para los 11 equipos, se suma a la nueva **Caja** de cada escudería:
  - Ingresos: los contratos de patrocinio (cuota por carrera y bonus si se cumple el objetivo, ver abajo), derechos de TV (1,5 M) y premios por posición de cada coche (de 3 M al ganador a 200 K al 22º). Las carreras rápidas siguen con el patrocinio genérico por posición en constructores.
  - Gastos: logística (900 K en Europa, 1,8 M fuera), operativa del fin de semana (1,2 M), 60 K por parada, 2 M de reparación por abandono, dos semanas de nómina de personal y la nómina de pilotos repartida entre las carreras del calendario.
  - En **Finanzas** ves la evolución de la caja, el desglose de cada carrera y los totales de la temporada por concepto.
- Endpoints nuevos: `GET /leagues/{id}/season` (calendario, clasificaciones e informes de carrera) y `POST /leagues/{id}/races`.

### Patrocinadores (como en Motorsport Manager, `Sponsors`, `LocalGameApi.Sponsors.cs`)

- Cada coche tiene cuatro huecos: **principal** (pontones, ~1,6 M por carrera), **alerón delantero** (~650 K), **alerón trasero** (~600 K) y **morro** (~350 K). Sede → Patrocinios.
- Cada hueco libre recibe **3 ofertas** de 24 marcas inventadas (prestigio de 1 a 5 ★). Las ofertas se renuevan tras cada carrera. La posición en constructores marca el prestigio máximo: 5 ★ los dos primeros, 4 ★ hasta el 5º, 3 ★ hasta el 8º y 2 ★ el resto (3 ★ antes de la primera carrera). Las **Oficinas** multiplican el valor de las ofertas.
- Cada oferta trae una prima al firmar, una cuota por carrera, un **objetivo con bonus** (terminar, los dos coches en meta, top 10, puntos, los dos en puntos, top 5 o podio; cuanto más difícil, más bonus) y una duración de 3 a 8 carreras.
- **Firmar:** sin negociar. Cada oferta se firma tal cual, con ESCOGER. (El servidor rechaza los acuerdos «dinero ya» y «por carrera» de las versiones anteriores.)
- **Reparto:** del valor del hueco, el 70 % es la cuota fija y un 20 % por carrera de contrato se cobra al firmar, así que un contrato corto no trae la prima de uno largo. El bonus va del 22 % (terminar) al 150 % (podio) de ese valor.
- **Un objetivo por carrera:** todos los contratos pagan su cuota, pero en cada Gran Premio el equipo corre por el objetivo de **uno solo**, que es el único bonus que puede cobrar (`SetSponsorTarget`, `SponsorTarget`). Se elige en Sede › Patrocinios, en la tarjeta del próximo GP del Paddock, en la sala previa o antes de salir a la pista; online, hasta que empieza el fin de semana. Si no se elige, cuenta el más fácil (`Sponsors.Safest`). La IA elige el que más le renta según su puesto (`Sponsors.Best`). Tras la carrera se vuelve a empezar.
- El protocolo online sube a 8 por esta elección: las apps anteriores tienen que actualizarse.
- Al acabar el contrato, el hueco queda libre. Los equipos de la IA firman la mejor oferta de cada hueco libre.
- Los logos firmados salen en el coche (`CarDecals.UseLeague`): pontones, alerón delantero, alerón trasero y laterales del morro. Un hueco libre va sin logo.
- Los logos salen de `tools/make_decals.py` (`assets/decals/sponsor_*.png`).

### Pintura del coche (`Liveries`, `CarLivery.FromDesign`, Coche → Pintura)

- Doce diseños (Clásica, Banda, Flecha, Morro, Degradado, Chevrón, Onda, Cuchillas, Píxeles, Facetas, Mitades, Filetes) y tres colores elegibles de una paleta de 20: principal, secundario y acento. Cada diseño se elige por su miniatura, con los colores que se están probando (`CarLivery.Picture`). "Original" deja la pintura del equipo.
- **Los dibujos** salen de `tools/liveries/make_liveries.py` (curvas, filetes, tramas) y van en `assets/liveries/`: una máscara por diseño, con el segundo color en el rojo, el tercero en el verde y el de acento en el azul. La mitad de arriba es el coche de lado y la de abajo, desde arriba. El shader de `CarLivery` la busca por la posición de cada punto y corta los bordes al píxel. Sus `.import` llevan mipmaps y sin compresión de vídeo (`detect_3d` a 0). La silueta de las miniaturas, `side.png`, sale de `make_side.py`.
- Los once equipos tienen diseño propio (`CarLivery.Real`), con cuatro colores y su acabado (satinado, metalizado). Los dibujos dejan libres los huecos del patrocinador y del dorsal, que va también en la cubierta del motor. Los alerones de las piezas evolucionadas van lisos, con las puntas en el segundo color.
- El taller enseña el coche con la pintura al momento (`CarLivery.Preview`). Al guardar (`SetLivery`, PUT `/leagues/{id}/teams/{teamId}/livery`), los dos coches la llevan en garaje, paddock y carrera, y así la ven todos los jugadores (`LeagueCarResponse.Livery` → `CarLivery.UseLeague`).
- Las carreras rápidas usan la pintura de cada equipo.

### Desarrollo del coche (como en Motorsport Manager)

Todos los equipos empiezan la liga con el mismo coche: seis piezas Mk1 en cada coche (alerón delantero, alerón trasero, motor, caja de cambios, suspensión y frenos), sin bonus y con un 85 % de fiabilidad. Las reglas están en `CarDevelopment` y el servidor local en `LocalGameApi.Development`.

- **Estadísticas**: cada pieza suma puntos a una o dos estadísticas: velocidad punta, aceleración, frenada, curvas rápidas y curvas lentas. Cada circuito las pondera según su perfil de velocidades (`TrackWeights`), y la era aplica además su propio énfasis (`EraWeights`): Madring pide curvas lentas y Spa o Monza, velocidad punta. El ritmo de cada coche se mide frente al coche medio de la parrilla (`GridPace`), así que los tiempos por vuelta siguen siendo reales aunque las diferencias crezcan.
- **Fábrica** (página **Coches**), como la pantalla de construir piezas del Motorsport Manager 4, en dos pasos. Puede haber 2 diseños a la vez y solo uno por pieza.
  1. **Qué pieza** (`BuildPartChoice`): una tarjeta grande por pieza con su render (como en MM4: `assets/ui/parts/<Pieza>.png`, hechos con `tools/blender/make_part_cards.py` a partir del coche de 2026 (alerón delantero de 4 elementos y nariz larga y baja, alerón trasero de cuchara con cuello de cisne y sin beam wing, V6 turbo híbrido con escapes de lámina dorada, suspensión push-rod de brazos aerodinámicos, disco carbono-carbono taladrado) — fibra de carbono con detalles naranja y amarillo; `PART=<nombre>` renderiza solo una, Cycles en CPU, fondo transparente; el mismo render sale pequeño en la cabecera del paso 2), su departamento, las estadísticas que mejora, tu mejor pieza y lo que lleva montado cada coche con su estado. Las que ya están en fábrica aparecen así y no se pueden tocar. Al tocar una pasas al segundo paso; **‹ CAMBIAR PIEZA** te devuelve al primero.
  2. **Cómo se diseña**, en dos partes:
  - **Asignas a cada técnico su trabajo** (`CarDevelopment.Offer`). Los técnicos son los tres jefes de departamento. Cada uno pone en la pieza **prestaciones** (por su habilidad de diseño) o **fiabilidad** (por su habilidad de fiabilidad), y la tarjeta muestra lo que aportaría en cada caso. En una pieza de su propio departamento aportan entero (Aerodinámica para los alerones, Motor para motor y caja, Chasis para suspensión y frenos); en las demás, algo menos de la mitad. En su departamento, un técnico aporta 2,6 × diseño/100 puntos de prestaciones o 0,045 × fiabilidad/100 de fiabilidad. La fiabilidad ahora se nota sobre todo en el desgaste y en las reparaciones, y menos en las averías, para que ir a prestaciones compense.
  - **Eliges al diseñador jefe** (`LeadBoost`, `LeadOdds`). Su liderazgo da un **boost** de −2 a +2 puntos, y su innovación y liderazgo fijan la probabilidad de que la pieza salga **mejor** o **peor** de lo previsto.
  - A la derecha está la pieza tal como saldría (`Forecast`): el enfoque elegido (que fija los días y el coste), las unidades, la mejora prevista, la fiabilidad, una barra con las probabilidades y las estadísticas estimadas de cada coche (de ahora a después).
    - Conservador: base de +3 a +6, 92 % de fiabilidad, 5 días y 3 M.
    - Equilibrado: base de +6 a +10, 85 % de fiabilidad, 9 días y 5 M.
    - Arriesgado: base de +10 a +16, 72 % de fiabilidad, 14 días y 8 M.
    - La base se queda en un 80 % y la escalan la era y la instalación del departamento. Sobre ella se suma lo que aporta cada técnico y el boost del jefe.
  - **El resultado se decide al empezar el diseño** y se ve al fabricarse: si sale mejor, queda en lo alto del rango o un punto por encima; si sale peor, abajo o un punto por debajo; si no, cae en cualquier punto del rango.
  - Cada unidad cuesta 1 M más. La mejora se suma a la mejor pieza de ese tipo que ya tengas. Se paga del presupuesto de desarrollo y, cuando se acaba, de la caja.
  - La IA reparte a sus técnicos con `AutoPlan`: cada uno donde es más fuerte, el de la pieza siempre en prestaciones, y lidera el mejor líder. Contrata un jefe para cada departamento. El mercado tiene 48 jefes para que siempre queden libres.
- **Piezas por coche**: al terminar el diseño, las unidades van al almacén y cada una se monta en un coche (**MONTAR C1/C2**). Los dos coches del mismo equipo pueden llevar piezas distintas y rendir distinto.
- **Desgaste y averías**: cada carrera las piezas montadas pierden un 5 % de estado más un 15 % de lo que les falta de fiabilidad (una pieza de 0,70 aguanta unas cinco carreras antes de perder rendimiento; una de 0,90, unas siete). Por debajo del 50 % de estado rinden algo menos (hasta 3 puntos); el riesgo de verdad es la avería. En invierno las piezas montadas se reconstruyen y empiezan la temporada como nuevas. **REPARAR TODAS** arregla de una vez las que bajan del 70 %. Cada pieza tiene una probabilidad de romperse de (1 − fiabilidad) × 5 %, más un 4 % si está por debajo del 30 % de estado: un coche con seis piezas nuevas de 0,85 tiene un 4,4 % de avería por carrera, así que la parrilla pierde un coche o así por carrera por averías, como en la F1 actual.
  - En carrera, el coche con la avería suele volver renqueando a su garaje y abandona, sin bandera amarilla; una de cada cuatro veces se para en la pista y dirección de carrera actúa como en un accidente (casi siempre VSC).
  - La pieza rota vuelve muy dañada. **REPARAR** la deja nueva por 400 K.
- **IA**: los equipos de la IA diseñan desde la pretemporada (un diseño a la vez, normalmente equilibrado y para la pieza más atrasada), montan sus mejores piezas en los dos coches y reparan las muy gastadas.
- En la página Coches ves lo que pide el próximo circuito frente a las estadísticas de tus coches y su riesgo de avería. El ritmo frente a los rivales no se muestra: se descubre en el test de pretemporada y en las carreras.
- Endpoints: `GET /leagues/{id}/cars` y `GET|POST /league-teams/{leagueId}/{leagueTeamId}/development` (`/designs`, `/parts/{id}/fit` y `/parts/{id}/repair`).

### Progresión de los pilotos (como en Motorsport Manager)

`DriverProgression` (src/Domain): cada Gran Premio da experiencia a los pilotos que corren para un equipo —
30 XP por correr + 3 por cada puesto por delante del último (un abandono, 20) — multiplicada por la
**obtención** del piloto (`XpRate`, en %: ~140 % con menos de 23 años, ~115 % hasta 27, ~90 % hasta 31, ~65 %
hasta 35, ~45 % después, ±12 % personal) y por el **Centro de pilotos** (`Eras.SimulatorXp`, +12 % por nivel).
Cada 100 XP es un **punto de mejora**; en Equipo › Pilotos › Habilidades cada estadística tiene un botón **+**
que gasta un punto en +1, hasta su potencial (los jóvenes tienen más margen: `Room`). Lo entrenado se guarda en
`LeagueDriverResponse.Trained` y cuenta en carrera: `Drivers.UseLineup(lineup, trained)` aplica
`DriverProgression.Apply` (cada punto vale 2,5 en la escala de la simulación y el ritmo suma también a la
habilidad). Los equipos de la IA gastan sus puntos al momento (`AiPick`: ritmo, frenada y pilotaje primero).
API: `POST /leagues/{id}/drivers/{driverId}/train`.

### Edad, retiro y nuevas generaciones

`Generations` (src/Domain) y `LocalGameApi.Generations`: los pilotos cumplen un año por temporada (los reales empiezan con su edad de verdad, por la fecha de nacimiento de `drivers.json`; la primera temporada es 2026).

- **Al empezar cada temporada** (`TurnOfTheYear`): hasta los 28 avanzan parte del camino a su potencial (un 22 % con 19 o menos, un 8 % a los 28), luego se mantienen y desde los 33-36, según cada uno, bajan: primero ritmo y salidas, lo último la regularidad y los neumáticos. Lo que quitan los años baja también el potencial. Se guarda como puntos entrenados (`Trained`, que puede ser negativo). También cambia su `XpRate`.
- **Retiro** (`RetireChance`, `AnnounceRetirements`): a mitad de temporada anuncian si es la última. Desde los 35 (un 8 %) y cada vez más; mucho menos si va entre los cinco primeros, más si no tiene asiento o ya no rinde, la mitad en la primera temporada de la liga. Sin asiento pueden dejarlo desde los 30. Corren hasta el final y no se pueden renovar. Quedan en `Drivers` con `RetiredSeason` para los históricos.
- **Regen**: por cada retirado llega un joven de 17-18 años como agente libre. Todo él (nombre, país, habilidades y potencial) sale de su clave `regen-<semilla>-<habilidad heredada>`, así que servidor, móvil y carrera ven siempre al mismo sin enviar nada más. Destaca en lo mejor del que se fue. Cuatro de cada diez tienen un potencial de 79-84; un 5 %, de 92 o más. En el mercado se ve su potencial como una horquilla.
- La IA valora parte del potencial de los menores de 25 al fichar.

### Academia de pilotos

`Academy` (src/Domain), `LocalGameApi.Academy` y Equipo › Academia. Cada equipo forma a sus juveniles; el nivel de la **Academia** de la sede da las plazas (1, 2 desde el nivel 3, 3 en el 5), los candidatos (3, 4 desde el 4), su calidad, lo fina que es la horquilla de potencial y la formación (+8 % por nivel). Ya no da ritmo directo a los titulares.

- **Candidatos** (`EnsureCandidates`): cada temporada, de 16-17 años; ficharlos cuesta 800 K y 100 K por Gran Premio. Son jóvenes de `Generations` con algo menos de potencial (`Rough`), para que once academias no llenen la parrilla de estrellas.
- **Curso** (`RunAcademies`, tras cada GP): corren en categorías inferiores (`JuniorPosition`: su media frente a lo normal a su edad, con mucha suerte), ganan experiencia y la gastan solos según lo que entrenan (completo, velocidad, cuerpo a cuerpo o cabeza).
- **Desde los 18**: **subirlo** (contrato de esta temporada y dos más; con los dos asientos ocupados, alguien sale), **cederlo** a un equipo de la IA hasta final de temporada (gratis si es tan bueno como su peor piloto; si está verde, 300 K por punto de diferencia desde el tercero, hasta 12) o **venderlo** a la academia de un equipo de la IA con caja. A los **21** queda libre; se avisa a dos carreras del final.
- Un cadete es un `LeagueDriverResponse` con `AcademyTeamId` (fuera del mercado) o `LoanFrom` (cedido). El mercado se mantiene en unos 34 pilotos: los regen cubren lo que falte, y si sobran, los libres que nadie quiere lo dejan.
- La IA ficha a quien pueda llegar a 86, y sube a los suyos cuando le queda un asiento y son mejores que lo que hay libre.
- API: `GET` y `POST /leagues/{id}/teams/{teamId}/academy` (`AcademyActionRequest`).

### El coche cambia con el desarrollo (`CarKits`)

Como en Motorsport Manager, cada pieza tiene tres aspectos según su generación (`CarDevelopment.VisualTier`: Mk1-2 el coche de serie, Mk3-4 nivel 2, Mk5 en adelante nivel 3). Los niveles 2 y 3 son kits hechos en Blender con el propio coche (`tools/blender/make_car_hd.py`, que proyecta las piezas sobre su carrocería), en `assets/others/car/kits_hd/<Pieza>_<nivel>.glb`:

- **Alerón delantero** (sustituye al original): más elementos, flaps que suben hacia endplates más altos, footplates; en el 3 canards y el último flap en el color del equipo.
- **Alerón trasero** (sustituye al original): plano y flap con endplates con lamas y beam wing; en el 3 plano en cuchara, cuello de cisne, endplates redondeados pintados y la cápsula del DRS.
- **Motor**: branquias de refrigeración en los pontones; en el 3 aleta de tiburón en la cubierta y álabes en las tomas.
- **Caja de cambios**: strakes del difusor y aletas del borde del suelo; en el 3 difusor más profundo con vallas y ala en el borde del suelo.
- **Suspensión**: carenados aerodinámicos de los triángulos delanteros; en el 3 también los traseros y aletas en las manguetas.
- **Frenos**: tomas de los conductos delanteros; en el 3 más grandes, con aletas, y conductos traseros.

Los kits usan los materiales del coche (`Dark_Black`, `BaseColor`), así que se pintan con la librea del equipo. Se ven en carrera (coches de liga), en el garaje de Coche › Piezas y en el Paddock.

### Temporadas, eras e instalaciones

- **Temporadas encadenadas**: la liga ya no se cierra. La última carrera lleva al **fin de temporada**, que muestra a los campeones (quedan en el historial de la Clasificación). Después, **EMPEZAR LA TEMPORADA N**:
  - Se pagan los premios de constructores, de 30 M al campeón a 10 M al último.
  - Cada equipo recibe el dinero de desarrollo de la era.
  - El gasto de la temporada vuelve a cero y las piezas montadas se reconstruyen.
  - Se vuelve a la pretemporada. Los pilotos y el personal siguen en sus equipos.
- **Reparto coche / piloto**: lo fija cada era como el porcentaje de la varianza del ritmo que viene del coche.
  - Con una dispersión total de 2 % (σ), el coche vale `0,02 × √reparto / 2,4` por punto. El 2,4 es la σ medida de los puntos de coche de la parrilla a mitad de era, con las fábricas de la IA.
  - El ritmo del piloto (`Drivers.SkillScale`) se escala a `0,02 × √(1 − reparto) / 0,017`. El 0,017 es la σ del roster.
  - En el reglamento inicial es un 80 % coche y un 20 % piloto: el piloto pesa ×0,53 y cada punto de coche vale un 0,75 %.
  - Las carreras rápidas estiran las diferencias de coche de la parrilla real para mantener el mismo reparto.
- **Reglamentos** (`Eras`, tabla `reglamentos`): cuánto pone el coche, qué premian los circuitos, cuánto rinde cada departamento, el dinero y lo que vale cada edificio de la sede. El juego trae nueve: Reglamento 2026 (80 / 20, tope de 70 M), Era V10, V8 congelados, Era híbrida, Efecto suelo, Combustible sostenible, Turbos de los 80, Suspensión activa y Un juego por carrera.
- **Lo que cambia en el GP** (`RaceRules`, columnas `repostaje`, `cambio_neumaticos`, `energia` y `ayuda_adelantar`): la carrera, las estrategias, la IA, la radio, las pantallas y el circuito lo leen de ahí.

  | Reglamento | Gasolina | Neumáticos | Energía | Para adelantar |
  |---|---|---|---|---|
  | Reglamento 2026, Combustible sostenible | Toda desde la salida | Libres, dos compuestos | Batería | Modo adelantamiento |
  | Era híbrida, Efecto suelo | Toda desde la salida | Libres, dos compuestos | Batería | DRS |
  | V8 congelados | Toda desde la salida | Libres, dos compuestos | KERS | DRS |
  | Era V10, Turbos de los 80 | Repostaje | Libres, dos compuestos | Nada | Nada |
  | Suspensión activa | Toda desde la salida | Libres, dos compuestos | Nada | Nada |
  | Un juego por carrera | Repostaje | Los de la salida | Nada | Nada |

  - **Repostaje** (`FuelModel`): se sale con la gasolina de la primera tanda y en cada parada entra la de la siguiente, a 9 kg/s más 1,6 s de enchufar. La parada dura lo que tarde lo más lento, gomas o gasolina. La carga justa, normal o con margen son 0,3, 1,2 o 3 vueltas de más sobre la parada prevista. En boxes salen un mecánico con la manguera y su ayudante (`PitCrews`).
  - **KERS** (`EnergyModel`): se llena frenando en cada vuelta y da unos 6,7 s de empuje (+4,5 %): repartido por las rectas, guardado o todo de golpe.
  - **DRS**: +3,2 % a menos de un segundo, desde la vuelta 3 y nunca con la pista mojada. Se abre de verdad el plano del alerón trasero (nodo `DRS Flap`), y los carteles de la pista dicen DRS en vez de OT.
  - **Un juego por carrera**: las gomas se gastan un 55 % menos y no hay regla de los dos compuestos; solo se cambian por lluvia, daños o un neumático destrozado.
  - `dotnet run -- track 2` corre carreras con todos los reglamentos y resume paradas, gasolina y adelantamientos.
- **Cuándo cambian** (`PressureCause`, `LocalGameApi.Rules`, tabla `reglamento_presion`): no duran un número fijo de temporadas. Cada carrera suma **presión sobre la FIA** por lo que va mal: dominio (un equipo gana casi todo), aburrimiento (menos de 8,5 adelantamientos por coche), dinero (equipos con menos de 10 M), seguridad (abandonos) y desgaste (temporadas con el mismo reglamento).
  - Con 100 puntos al acabar una temporada, la FIA anuncia que la siguiente es la última (`EraLastSeason`, `EraCause`). Lo normal son 3 o 4 temporadas; como poco 2 y como mucho 6 (`temporadas_min` y `temporadas_max` de cada reglamento).
  - `dotnet run -- eras 5` simula temporadas y enseña qué pesa en cada una.
- **Votación del reglamento**: en esa última temporada, entre 3 propuestas (Campeonato › Reglamento); las que dan respuesta a lo que rompió el anterior salen tres veces más. Se cierra tras la ronda central. Los equipos de la IA votan al cerrar, por el que más valora sus instalaciones. Un manager que no vota se abstiene.
- **Normas deportivas** (`SportingRules`, `SportingNorm`, tabla `normas`): los puntos (también por la pole, la vuelta rápida o la última carrera doble), el tope de gasto, los premios de constructores, el reparto del túnel y el dinero de desarrollo. Siguen como estén votadas aunque cambie el reglamento.
  - **Una votación por temporada**: tras la última carrera sale **una sola propuesta al azar** entre las que cambiarían algo (las votadas en las dos últimas temporadas esperan). Cada equipo vota a favor, en contra o se abstiene hasta que se cierra la ventana de contratos; sale adelante con más votos a favor que en contra y se aplica desde la temporada siguiente.
  - La IA vota al abrirse, por lo que habría ganado o perdido esa temporada con el cambio, por su sitio en la tabla y por su caja, con algo de capricho.
  - **Cambio de circuito**: una propuesta más, que solo puede salir si hay circuitos en `LeagueCalendar.Events` fuera del calendario de la liga. Los circuitos nuevos entran solos.
  - Se ve al celebrar el final de temporada (pestaña VOTACIÓN), en Campeonato › Reglamento, como aviso en el Paddock y por correo.
- **Tablas de Supabase**: `reglamentos`, `normas` y `reglamento_presion`, con una columna por cosa que se puede retocar y su explicación (`tools/rules/schema.sql`). El servidor lee las filas activas cada 5 minutos (`RulebookSource`, `RulebookRows`); una fila sin sentido se queda fuera y sale en el registro. Las ligas locales usan las que trae el juego.
  - Una liga guarda su propia copia de lo que usa (`League.Regulations`, id `v10#3f2a…`, con la huella de su contenido): retocar una fila solo se nota en la próxima votación.
  - `dotnet run -c Release --no-build -- seed > ../../tools/rules/seed.sql` escribe las filas que trae el juego, y `-- tables fichero.json` compara las de Supabase con ellas.
- **Transición**: con la próxima era ya votada, en Coches puedes invertir en cada departamento (aerodinámica, motor y chasis) para el coche nuevo. Lo invertido se convierte en los puntos de partida de sus piezas Mk1: 4 M dan +4, 9 M dan +6 y 25 M (el máximo) dan +10, escalados por la era. Cuenta para el tope de gasto.
  - Al empezar la nueva era todos los coches vuelven a Mk1 con esos puntos, y los diseños en marcha se pierden.
- **Tope de gasto**: los diseños, las reparaciones y la transición de una temporada no pueden superar el tope de la era (si la era lo tiene).
- **Instalaciones** (detalle más abajo, en Sede en 3D): se pagan con la caja, no cuentan para el tope y solo puede haber una obra a la vez.
- **Sede en 3D** (Sede › Instalaciones): el campus del equipo visto desde arriba. `HqCampus` lleva la cámara, los toques y las etiquetas; `HqScenery`, todo lo que se ve.
  - **El campus:** nueve parcelas, cada una con su edificio en el nivel que tiene, y encima el nombre y las estrellas. El plano (`Plan`, `Loop`, `BackEast`, `Avenue`, `East`… en `HqScenery`) es el mismo a los dos lados: una calle rectangular con Comercial entre dos estanques; la Fábrica y el Centro de pilotos unidos a sus lados cortos; detrás, cuatro edificios en fila sobre la calle trasera, que sigue más allá de las esquinas; delante, una pista a cada lado de la avenida, que sube recta desde la carretera hasta la rotonda con el coche expuesto. Todo va en el color del equipo: remates, marquesinas, banderas, camiones, ropa del personal y el cartel de la entrada.
  - **Se mueve:** el personal pasea, ruedan karts en la academia y el coche en la pista de pruebas (sus trazados están repetidos en `make_hq.py` y en `HqScenery`), hay tráfico en la carretera y ondean las banderas. Las obras se marcan con una grúa, una excavadora y su vallado.
  - **Rendimiento:** suelo y vallas son dos mallas; árboles, coches aparcados, farolas y personas van en multimeshes; los edificios se funden con `MeshFlattener` y usan un material propio que calcula el reflejo del cielo y del sol. Los materiales con brillo y reflejos del motor perdían el sol en el renderizador móvil por software, igual que las mallas grandes tocadas por un `Decal` (por eso el coche va aquí sin pegatinas). El campus se conserva al refrescar la página (`KeepCampus`).
  - **Controles:** arrastrar mueve la vista, pellizcar o la rueda acercan, y al tocar un edificio se abre su ficha a la derecha. La ficha muestra el nivel, lo que hace ahora y en el siguiente nivel, cuánto la valora la era, el mantenimiento y el botón **AMPLIAR**.
  - **Los modelos:** salen de `python3 tools/blender/make_hq.py [nombre…]` (bpy) y van en `assets/props/hq/`. Cada edificio tiene los objetos L1…L5, uno por nivel (de 1.300 a 8.500 triángulos), en una parcela de 34 × 28 m con el frente en −Y. El material «Team» toma el color del equipo. En el mismo sitio están la grúa, la obra, la caseta, el cartel, la farola, el pedestal, el banco y el kart.
- **Instalaciones** (9, del nivel 1 al 5, todas empiezan en 1): obras de 5 / 9 / 15 / 24 M que tardan 7 / 10 / 14 / 18 días, y un mantenimiento por carrera que crece deprisa (40 K en el nivel 1, 450 K en el 5). El precio depende de cómo quedaste la temporada anterior en constructores (`PlaceFactor`): el campeón paga un 15 % más y el último un 25 % menos.
  - Túnel de viento, centro de motores y taller de chasis: +6 % por nivel en los diseños de su departamento.
  - **Fábrica:** los diseños cuestan un 5 % menos por nivel y, a nivel 3, un tercero a la vez.
  - **Pista de pruebas:** las piezas nuevas salen con 1,5 puntos más de fiabilidad por nivel y las montadas se gastan un 5 % menos.
  - **Comercial** (`Offices`; antes Oficinas y Hospitality): ofertas de patrocinio un 7 % mejores por nivel y el acto semanal, un 25 %.
  - **Centro de pilotos** (`Simulator`; antes Simulador y Centro de rendimiento): +12 % de experiencia y vueltas un 5 % más regulares por nivel.
  - **Centro de datos** (antes también Ojeadores): un 2 % menos de desgaste de neumáticos por nivel y previsión de lluvia.
  - **Academia:** tus juveniles (ver «Academia de pilotos»).
  - Todo (salvo la Academia) se multiplica por lo que la era valora cada instalación. En carrera, lo que afecta al coche llega por `LeagueRaceSetup.TraitsOf`.
- **Especialidades** (`Specialties`): al llegar al nivel 3 y al 5, cada edificio elige una de dos (36 en total: producir más barato o más rápido, más potencia o más fiabilidad…). La primera elección es gratis y al momento; cambiarla cuesta 3 o 5 M y una semana de obras (`FacilityWorks.Specialty`). Se guardan en `LeagueTeamResponse.Specialties` ("Factory3" → id) y las aplican el servidor y las pantallas con las mismas funciones.
- **La ficha** dice qué hace el edificio ahora y en el nivel siguiente, en cuántas carreras se paga (Comercial) o cuánto ahorra por diseño (Fábrica), el nivel de los rivales, lo que vale en esta era y en la próxima si ya se ha votado, y sus especialidades.
- **La junta reparte beneficios** (`Eras.Dividend`): al empezar una temporada se lleva la mitad de la caja que pase de 60 M. Se avisa al abrirse la ventana de contratos.
- **Ligas de antes** (`EnsureHeadquarters`): los edificios unidos conservan el nivel más alto y se devuelve lo que costó el otro.
- **IA**: cada equipo tiene su carácter, que decide cuánto arriesga en los diseños, si lleva uno o dos a la vez y cuánto prepara la nueva era. Además amplía la sede cuando le sobra caja, según su propia idea de lo que hace falta y lo que valora la era, y elige sus especialidades.
- Endpoints: `GET /leagues/{id}/era`, `POST /leagues/{id}/era/votes`, `POST /leagues/{id}/rules/votes`, `POST .../development/facilities/{facility}/upgrade`, `POST .../development/facilities/{facility}/specialty` y `POST .../development/prep`.

## Tests

```
cd tests/SimTests
dotnet run            # todo (carreras + liga)
dotnet run -- online  # solo el flujo de liga del servidor local
dotnet run -- rules   # reglamentos, normas y sus votaciones
dotnet run -- weather # liga + clima (sin la batería de carreras)
```

Comprueban el determinismo (misma semilla, misma carrera), que la carrera llega a la bandera, el safety car, las paradas en boxes y las carreras cortas a x8 en los 8 circuitos.

## Regenerar circuitos

```
cd tools && npm install
node bake.mjs ../../../MotorsportManagerRaceSimulatorDemo/src/entities/track/tracks
node gen.mjs
```

## Exportar a Android (APK)

**Sin abrir el editor:** doble clic en `build-scripts/build_apk.bat` (Windows). Hace `git pull`, importa los recursos y exporta el preset `Android` en modo debug a `demo-racing.apk` con Godot en línea de comandos (`--headless --export-debug`). Busca Godot 4.7.2 .NET en Descargas; si está en otro sitio, edita la línea `set "GODOT="`.

**Desde el móvil (Termux):** `build-scripts/build_apk_termux.sh` hace lo mismo dentro de Ubuntu en `proot-distro` (Godot .NET arm64, .NET 9, plantillas Android, firma debug) y deja la APK en Descargas. Las instrucciones están al principio del script.

> Godot para Android no sirve para este proyecto: el editor de Android no admite C#.

1. En Godot, ve a **Editor → Manage Export Templates** y descarga las plantillas de 4.7.2 (mono).
2. Instala **OpenJDK 17** y el **Android SDK** (lo más sencillo es con Android Studio) e indica sus rutas en **Editor Settings → Export → Android**.
3. Ve a **Project → Export → Add… → Android**. Para pruebas sirve el keystore de debug que Godot genera solo.
4. Pulsa **Export Project** y obtendrás el `.apk`. Con el móvil conectado por USB y la depuración activada, el botón de Android de la barra superior lo instala y lo lanza directamente.

Las carpetas de Kenney que no se usan (OBJ, FBX, STL, DAE y renders PNG de todos los kits, y el kit de barcos entero) llevan un `.gdignore`: Godot no las importa y no engordan el APK. Si quieres usar alguna, borra su `.gdignore`.

## Safety car y vehículos del paddock

Los hace un solo script, `tools/blender/make_vehicles.py` (con el módulo `bpy`; con un nombre detrás, solo ese). El safety car y la ambulancia son una carrocería de una pieza (`Skin`) en la que se **recortan** cristales, faros, juntas, rotulación y pasos de rueda; los demás llevan los paneles pegados sobre un casco (`hull` y `panel`).
- **Safety car** (`assets/props/safety_car.glb`, ~8.400 triángulos): GT coupé de 4,72 m reales a la escala del F1, blanco con franjas rojas y techo negro, "SAFETY CAR" en las puertas y en la cola, y la barra de luces en el techo. Sin logotipos de ninguna marca. `SafetyCarView` hace parpadear la barra sustituyendo el material `SCLights` por el suyo. Si falta el `.glb`, vuelve al deportivo de Kenney.
- **Paddock** (`assets/props/paddock/`): `truck`, `ob_truck`, `ambulance`, `buggy` y `helicopter`, en metros. Los costados (x 1,29) y el techo (z 4,06) del remolque son planos porque el juego pega ahí los rótulos del equipo.

## Actualizaciones de la app

El juego se actualiza desde dentro, sin desinstalar:

- **Publicación:** cada push a `main` que toca el juego lanza `.github/workflows/android-release.yml`. Compila los plugins de Android, exporta la APK firmada con el keystore de release (secreto `ANDROID_KEYSTORE_BASE64`; alias y contraseña por defecto los del keystore de depuración de Godot, o `ANDROID_KEYSTORE_ALIAS` y `ANDROID_KEYSTORE_PASSWORD`; `tools/set_release_secrets.ps1` lo deja en el portapapeles y abre la página) y la publica como Release `build-N` (N = 100 + número de ejecución, que también es el `versionCode` y va en `data/build.json`).
- **Sin preguntar:** al arrancar, el juego pregunta al servidor `GET /version` (el servidor mira a qué Release redirige `releases/latest` cada 2 minutos). Si hay una build más nueva la descarga sola y la cabecera de los menús lo muestra (`UpdateBadge`: «ACTUALIZANDO 110 · 42 %», y «INSTALAR BUILD 110» cuando está lista). Las builds del editor (0) no se actualizan.
- **Obligatoria si cambia el online:** `GameVersion.Protocol` sube cuando el juego online cambia de forma que una app antigua no puede seguirlo. Cada petición y el WebSocket llevan `X-Game-Protocol`; el servidor rechaza otro protocolo con 426 `UpgradeRequired` (salvo `/health`, `/version` y `/auth/*`) y la app descarga la versión nueva (la cabecera pone «NECESARIA PARA JUGAR ONLINE»); sin conexión se sigue jugando.
- **Descarga en segundo plano:** se la pasa al `DownloadManager` de Android (plugin `AppUpdater`: `startDownload`, `downloadStatus`, `installDownload`), así que sigue con el juego en segundo plano o el móvil bloqueado, con su progreso en las notificaciones. `UpdateWatcher` la sigue cada segundo y al volver al juego, y al terminar abre el instalador (Android siempre pide confirmar; desde la cabecera se vuelve a abrir). La descarga en curso se recuerda en `user://update.cfg` si se cierra el juego. Las apps anteriores a este plugin descargan dentro del juego.
- **Instalación:** el plugin `AppUpdater` (en `addons/google_sign_in/android`, con su `FileProvider` y el permiso `REQUEST_INSTALL_PACKAGES`) abre el instalador de Android, que la pone encima conservando los datos. La primera vez Android pide permiso para instalar desde el juego. Fuera de Android abre la descarga en el navegador.
