# Atilen · Backend

API de **Atilen**, la plataforma con la que un club de fútbol de categoría absoluta (amateur, regional y
nacional) se gestiona entero, del vestuario a la taquilla: sus técnicos y sus plantillas, los entrenamientos y las
convocatorias, el acta de cada partido con su vídeo y la nota de cada jugador, la taquilla, los pases entre clubes y la
nota a los árbitros. Lo público de cada liga (calendario, clasificación, actas oficiales, previsor de resultados y notas
de los árbitros) se consulta sin cuenta.

- **Club**: vincula sus equipos y da de alta a sus técnicos temporada a temporada mediante **nombramientos** con un
  código de acceso. Lleva su licencia y su espacio de vídeo, la **taquilla** de sus partidos en casa (también en directo
  desde la puerta), los **pases** (los da, los vende y cobra su saldo) y la nota al equipo arbitral de sus partidos.
  Consulta todo lo de sus plantillas, pero no lo escribe, y ve la agenda de todos sus equipos junta.
- **Cuerpo técnico** nombrado: gestiona la plantilla de su equipo (fichas importadas de futbolasturiano.es o añadidas a
  mano, lesiones, entrenamientos, convocatorias) y, tras cada partido, registra el **acta interna**: minutos, goles,
  asistencias, tiros, tarjetas... de cada jugador; la **nota** no la pone nadie: se calcula con esos datos. Esa acta se
  **compara con el acta oficial** que publica la federación (asturfutbol.es) y, si el equipo graba el partido, el cuerpo
  técnico puede **subir el vídeo** (lo atiende el **servicio de vídeo**, un segundo proceso que lo sirve y lo comprime
  sin bajar de 1080p; el analizador **Ojeador** propone con él el acta interna), que su plantilla ve gratis y quien
  tenga un pase del partido.
- **Jugador**: se da de alta con el código personal de su ficha y ve cuánto aporta: a nivel individual, a su equipo y
  frente al resto de la liga; tiene la agenda de su equipo y firma sus convocatorias.
- **Sin club**: jugadores y entrenadores también pueden darse de alta con una licencia individual para sus herramientas
  propias (seguimiento de equipos y jugadores y, el entrenador, su biblioteca, su planificación y la previa de cualquier
  partido).

Lo interno de cada plantilla es **privado**: de fuera solo se ve con un **pase** del partido, que el club o su cuerpo
técnico manda directamente a una cuenta (otro club, un técnico o un jugador) o da a quien se lo pide desde la app, si la
plantilla lo permite.

El frontend vive en su propio repositorio: [Atilen-Front](https://github.com/diegoesp10/Atilen-Front).

## Arranque rápido

Requisitos: .NET 10 SDK y una instancia de **SQL Server** (2019 o posterior; vale Express, Developer o LocalDB).

```bash
dotnet run --project src/Atilen.Api --launch-profile http
```

La API escucha en `http://localhost:5080`; la referencia OpenAPI en `http://localhost:5080/docs` y el documento en
`http://localhost:5080/openapi/v1.json`. Los vídeos (subida, reproducción, descarga y compresión) los atiende el
**servicio de vídeo**, otro proceso de la misma solución que se arranca aparte (en Visual Studio, los dos proyectos a la
vez) y escucha en `http://localhost:5081` con su propia referencia en `/docs`; para comprimir necesita `ffmpeg` en el
PATH (`winget install Gyan.FFmpeg`; sin él los vídeos se quedan en cola, tal cual se subieron):

```bash
dotnet run --project src/Atilen.Videos --launch-profile http
```
Al arrancar crea las dos bases de datos si no existen (la del entorno y la de datos reales que comparten todos,
`atilen_DatosReales`), aplica sus migraciones pendientes y, si este proceso es el que descarga (ver *Datos reales
compartidos*), sincroniza las ligas con el proveedor configurado y lo copia a la base del entorno: una base de datos
vacía queda lista para usar con los datos reales en unos minutos. Las cadenas de conexión de desarrollo
(`appsettings.Development.json`) apuntan a la instancia local por defecto con autenticación de Windows:
`Server=localhost;Database=Atilen;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=True` y, para los
datos reales (`ConnectionStrings:RealData`), la misma con `Database=atilen_DatosReales`. Para otra instancia
(`localhost\SQLEXPRESS`, `(localdb)\MSSQLLocalDB`) o con usuario y contraseña, cámbialas ahí o en
`ConnectionStrings__Default` y `ConnectionStrings__RealData` (ver *Configuración y secretos*). Por defecto usa
**futbolasturiano.es** (datos reales de las ligas asturianas, ver más abajo); sin red se puede cambiar a
`FootballData:Provider = "fake"`, que genera tres ligas ficticias.

En `src/Atilen.Api/Atilen.Api.http` hay peticiones de ejemplo del flujo principal (altas, también sin
club; club y nombramientos; plantilla, acta y comparador; subida del vídeo al servicio de vídeo; pases; jugador;
administración); el resto de rutas está en la referencia de `/docs`.

## Documentación OpenAPI

La documentación la genera el soporte nativo de .NET (`Microsoft.AspNetCore.OpenApi`) a partir de los propios
endpoints y sus metadatos, sin Swashbuckle. Al arrancar, la raíz (`/`) redirige a la referencia.

| Ruta | Qué es |
|---|---|
| `/openapi/v1.json` | El documento **OpenAPI 3.1**: la fuente de verdad. Sirve para importarlo en Postman/Bruno/Insomnia o generar clientes tipados (`kiota`, `nswag`, `openapi-generator`). |
| `/docs` | Referencia interactiva renderizada con Scalar a partir del documento: endpoints agrupados por recurso en el orden del flujo de uso, cuerpo y parámetros de cada operación, respuestas posibles, ejemplos de cliente (C#/HttpClient por defecto, curl, fetch...) y autenticación Bearer para probar los endpoints protegidos. |

Cada operación lleva `operationId`, resumen, descripción con las reglas de negocio que aplica y los códigos de
error documentados; solo los endpoints protegidos muestran candado. Los campos de los cuerpos (`RegisterCommand`,
`CreateAppointmentRequest`, `RedeemAppointmentCommand`, `SquadPlayerRequest`, `MatchSheetRequest`, `JoinSquadAsPlayerCommand`...)
están descritos uno a uno con `[Description]`. El documento se enriquece con transformadores (`Hosting/OpenApiDocs.cs`):
título y descripción con el flujo de uso (los de cada proceso, en `Api/Infrastructure/ApiDocs.cs` y
`Videos/Infrastructure/MediaDocs.cs`), esquema Bearer y candado/401 solo en operaciones con `RequireAuthorization()`.

Disponibilidad por entorno (sección `OpenApi` de la configuración):

- **Development y FakeDatos**: siempre publicada y sin autenticación (salvo que configures `OpenApi:BasicAuth`, que entonces también aplica).
- **Otros entornos**: desactivada por defecto. Para exponerla en producción hay que habilitarla **y** protegerla con
  Basic Auth; sin credenciales no se publica (y se registra un aviso). Tanto `/docs` como `/openapi` piden usuario y
  contraseña:

```bash
OpenApi__Enabled=true OpenApi__BasicAuth__Username=docs OpenApi__BasicAuth__Password='una-contraseña-larga' dotnet run --project src/Atilen.Api
```

`OpenApi:RoutePrefix` cambia la ruta de la referencia (por defecto `docs`).

## Capas

| Proyecto | Responsabilidad | Depende de |
|---|---|---|
| `Atilen.Domain` | Entidades, value objects, reglas de negocio, eventos de dominio y contratos de persistencia (`ISquadStore`, `IClubStore`, `ICoachAppointmentStore`, `IOfficialSheetStore`, `IMatchVideoStore`, `ILicenseStore`, `IMatchPassStore`...). Sin frameworks. | — |
| `Atilen.Application` | Casos de uso (commands/queries con handlers), DTOs, validación (FluentValidation), cálculo de estadísticas, reglas de acceso a cada plantilla (`SquadAccess`) y puerta de licencias (`LicenseGate`), comparador de actas, los orquestadores de la compresión (`VideoProcessor`) y del análisis de vídeos (`VideoAnalysisProcessor`) y abstracciones que implementa la infraestructura (`IIdentityService`, `ITokenService`, `ICurrentUser`, `IFootballDataProvider`, `IOfficialSheetProvider`, `IRealData`, `IVideoStorage`, `IVideoTranscoder`, `IVideoAnalyzer`, `IVideoTickets`, `ILicensePaymentGateway`, `IPaymentGateway`, `IClubPayoutProvider`...). | Domain |
| `Atilen.Repository` | Fachada entre la API y la aplicación: una interfaz por recurso (`IAuthRepository`, `IClubsRepository`, `ICoachesRepository`, `ISquadsRepository`, `IPlayersRepository`, `ITrainingsRepository`, `ICompetitionsRepository`, `ITeamsRepository`, `IMatchesRepository`, `IVideosRepository`, `IVideoAnalysisRepository`, `IStatsRepository`, `IRefereesRepository`, `IPassesRepository`, `ILicensingRepository`, `IAttendanceRepository`, `IPersonalRepository`, `IAlertsRepository`, `ISearchRepository`, `IPresenceRepository`, `IPrivacyRepository`, `IModerationRepository`, `IAdminRepository`) que despacha el command/query correspondiente. Cada endpoint la llama en una línea. | Application |
| `Atilen.Infrastructure` | EF Core + SQL Server con dos contextos (`AppDbContext`, la base del entorno; `RealDataDbContext`, la de datos reales, con su bloqueo y su copia), ASP.NET Identity, emisión de JWT, proveedores de datos de fútbol, lector de actas y sanciones de asturfutbol.es, OpenStreetMap (Nominatim) para los campos, el planificador de trabajos (`JobScheduler`) y sus workers, almacenamiento de vídeos en Cloudflare R2 (`R2VideoStorage`), ffmpeg (`FfmpegTranscoder`), el analizador como proceso externo (`UvVideoAnalyzer`), tickets de reproducción y las pasarelas: licencias con Stripe o simulada; pagos de los pases y cobros de los clubes, simulados. `AddInfrastructure` registra todo (la API); `AddInfrastructureCore`, lo mismo sin los trabajos en segundo plano (el servicio de vídeo). | Application |
| `Atilen.Hosting` | Lo común de los dos procesos web: autenticación JWT (con la huella de la sesión) y políticas, usuario de la petición (`ICurrentUser`), errores como `ProblemDetails` (también los del propio framework: `FrameworkProblems`), cabeceras de seguridad, límite de llamadas, puerta de licencias (`RequireLicense`), salud y documento OpenAPI nativo + referencia Scalar (cada proceso pone su título y su flujo). | Application, Infrastructure |
| `Atilen.Api` | Minimal APIs agrupadas por recurso y composición de dependencias; aplica las migraciones de las dos bases y lanza los trabajos en segundo plano. | Repository, Hosting |
| `Atilen.Videos` | **Servicio de vídeo**: Minimal APIs bajo `/media` (subida por trozos, tickets, reproducción y descarga por rangos, borrado), el worker que comprime con ffmpeg y el reparto de la cola de análisis al trabajador de análisis (`/media/analyzer`, con su propia clave). Mismas capas, misma base y mismos permisos que la API; otro proceso para que el vídeo no la cargue. | Repository, Hosting |
| `Atilen.AnalysisWorker` | **Trabajador de análisis**: proceso de consola para el equipo con la GPU, sin web y sin base. Pide trabajo al servicio de vídeo por HTTPS con su propia clave (`/media/analyzer`), baja el vídeo con un enlace firmado (o lo lee del volumen de Docker si la app corre en el mismo equipo), lanza el analizador (`UvVideoAnalyzer`), cuenta cómo va y devuelve la propuesta. Lo arranca `Start-Analyzer.ps1`. | Infrastructure |
| `Atilen.Analisis` | **Analizador de vídeo «Ojeador»** (Python, GPU; su versión es la de `pyproject.toml` y `uv.lock`): detecta y sigue jugadores y balón, separa equipos, calibra el campo, lee los dorsales y saca posesión, eventos y un acta propuesta (`acta-propuesta.json`) a partir del vídeo del partido; con `--llm` (apagado por defecto: la app no lo pide) un modelo de lenguaje (Claude u Ollama) confirma eventos y redacta. La app lo lanza desde el trabajador de análisis (`Atilen.AnalysisWorker` → `UvVideoAnalyzer`, configuración `AnalysisWorker:*`; ver *Análisis del vídeo*) y tiene un visor aparte (`Start-Visor.ps1`). Ver su [README](src/Atilen.Analisis/README.md) y [docs/lector-videos.md](docs/lector-videos.md). | — |

Flujo de una petición:

```
Endpoint ──(1 línea)──▶ Repository (fachada) ──▶ Application (validación + handler) ──▶ Domain
                                                        ▲
                                     Infrastructure (stores EF Core, Identity, proveedor de datos)
```

## Dominio

- **Cuentas**: una cuenta es de **jugador** (`Player`, con posición y fecha de nacimiento; solo mayores de edad, porque
  la app es de categoría absoluta), de **cuerpo técnico** (`Coach`) o de **club** (`Club`). Identity guarda las
  credenciales; el JWT lleva el tipo de cuenta y el id del perfil (`account_type`, `player_id` / `coach_id` / `club_id`)
  y la huella de la sesión (`sst`): al cambiar la contraseña, los tokens anteriores dejan de valer.
- **Cuentas sin club**: un jugador o un entrenador puede darse de alta sin código (`independent = true` en el alta; el
  jugador da su nombre y su posición, el entrenador su nombre) y trabajar sin pertenecer a ningún club. El jugador no
  tiene ficha hasta que entra en uno, con el código personal o el de acceso que le den, como cualquier cuenta; lo
  interno de un club solo lo ve con un pase. Paga su **licencia individual** (`AccountLicense` con `Holder` = `Player`
  o `Coach`; conceptos `IndividualPlayer` e `IndividualCoach`, con los precios editables en /jobs): un mes de prueba
  (una vez por cuenta) y después por meses o por años. Si le cubre la licencia de un club no la necesita
  (`CoveredByClub`) y la que siga renovándose se cancela aparte. Nunca abre los datos privados de un equipo: cubre sus
  **herramientas propias**, que también tienen los jugadores y técnicos con club: el **seguimiento** (`Follow`: un
  equipo o la ficha publicada de un jugador, con una nota que solo ve quien sigue; hasta 100) y, el entrenador, su
  **biblioteca** (`Exercise` con `CoachId` en lugar de `SquadId`; copia ejercicios a la de su plantilla y desde ella),
  su **planificación** (`PlannedSession`: sesiones con ejercicios, sin plantilla, jugadores ni asistencia) y la
  **previa** de cualquier partido.
- **Escudos siempre propios**: `Team` no guarda ninguna URL de terceros; solo `CrestKey`, el archivo
  "{id}-{versión}.{ext}" de `Crests:Directory` que la API sirve en `GET /api/teams/{id}/crest?v=` (la versión cambia
  con cada escudo nuevo e invalida la caché). La sincronización de datos descarga el escudo que publica el proveedor al
  crear el equipo; el club puede sustituir el de sus equipos; y para el resto está la importación por URL de
  administración (nunca desde asturfutbol.es). Con `Crests:ClubUploadsOnly` (beta cerrada) solo valen los que suben
  los clubes: los demás ni se descargan ni se enseñan. Con `size` el escudo sale en miniatura PNG (64, 128 o 192 px;
  nunca se agranda) y sin el fondo blanco pintado alrededor (`CrestBackground`: si casi todo el borde de la imagen es
  blanco, ese blanco se vuelve transparente y el filo pierde el halo; lo blanco de dentro del escudo, cerrado por su
  contorno, se queda). Con la versión en la URL se puede guardar un año en caché; `r=` es la revisión de las miniaturas
  (`TeamCrests`), que se sube cuando cambia cómo se hacen para que el navegador no siga con las que ya tenía. Un equipo
  sin escudo muestra sus iniciales en el frontal.
- **Ficha del equipo** (`Team.Profile`): nombre oficial, sede, web, equipación y campo. Se conservan las que se
  descargaron de asturfutbol.es hasta el 22-10-2026; ya no se piden a la federación, de la que solo se leen las actas
  y las sanciones del comité.
  `ITeamProfileProvider` solo da el enlace a la ficha del equipo en la federación. Las **medidas del terreno de
  juego** (`PitchLengthM` × `PitchWidthM`, en metros) no vienen de ninguna web: las apunta el club del equipo
  (`PUT /api/clubs/me/teams/{teamId}/pitch`) y las usa el analizador de vídeo en los partidos que se juegan en ese campo.
- **Club**: solo puede haber una cuenta por club (`NormalizedName` único) y, en la beta cerrada
  (`Registration:ClubInviteRequired`), solo se da de alta con una invitación del administrador (`ClubInvitation`), que
  fija para qué club es. Darse de alta (con o sin invitación) no lo **verifica**: lo hace aceptar el correo que le
  llega al terminar el alta (*Verificar la cuenta*, igual que a técnicos y jugadores). Desde cuándo está verificado
  (`Club.VerifiedAt`) sale con su nombre en el buscador, en la lista y la ficha de sus equipos (`clubVerifiedAt`), en
  el catálogo y en su panel, y el frontal lo enseña con una insignia. Al darse de alta elige su nombre del
  **catálogo de clubes** (`GET /api/clubs/catalog`, `ClubCatalog`: los equipos del proveedor agrupados por las palabras
  significativas del nombre, primer equipo + filiales) y quedan vinculados todos sus equipos (`ClubTeam`; un equipo solo
  puede pertenecer a un club), que cubre su licencia. Puede añadir un filial que aparezca después, solo del mismo club
  del catálogo (si no, `club.team_not_filial`). Emite
  **CoachAppointment** (nombramientos): para un equipo y una temporada, con rol, nombre del técnico, un **código de
  acceso** de un solo uso y un periodo de validez que nunca pasa del final de la temporada. Un técnico se da de alta
  con un código (`RegisterCommand.AccessCode`) o sin club, y desde su cuenta canjea los que le den; al canjearlo entra
  en el cuerpo técnico de la plantilla del equipo (que se crea si no existe) hasta la fecha de validez. El club puede
  acortar, prorrogar (dentro de la temporada) o revocar el nombramiento; al revocarlo el técnico sale del staff. **El
  club gestiona el club, no las plantillas**: ve todo lo de ellas, como su cuerpo técnico, pero escribir en una
  plantilla (fichas, códigos, agenda, convocatorias, actas, lesiones, vídeos y su análisis) es solo del cuerpo técnico
  vigente (`Resolvers.SquadForStaffAsync`; al club se le responde 403 `squad.club_read_only`). Lleva los nombramientos,
  la licencia, la visibilidad de sus plantillas, los pases y su saldo, la taquilla y las notas a los árbitros, y consulta
  la agenda de todos sus equipos junta (`GetClubAgendaHandler`).
- **Squad** (plantilla): el agregado central y el **límite de privacidad**. Es la plantilla de un equipo en una
  temporada (una por equipo y temporada) y agrega:
  - `SquadStaff`: miembros del cuerpo técnico con su rol (`HeadCoach`, `AssistantCoach`, `Delegate`, `Physio`,
    `Analyst`, `Other`), el nombramiento que los trajo y su `ValidUntil`: todas las comprobaciones de "es staff"
    (`Squad.IsStaff(coachId, today)`, `SquadAccess`) descartan a quien ha causado baja **o ha caducado**. Todos llevan
    la plantilla por igual, salvo abrirla hacia fuera (la visibilidad, dar y revocar pases), que es solo del primer
    entrenador vigente (`HeadCoach`) y del club: `Squad.CanGrantAccess`, `SquadAccess.CanGrantAccessAsync` y
    `Resolvers.SquadForGrantingAccessAsync`; al resto del cuerpo técnico se le responde 403 `squad.head_coach_only`. Si
    la plantilla no tiene primer entrenador vigente, solo lo hace el club. El detalle de la plantilla lo dice en
    `canGrantAccess`.
  - `SquadPlayer`: fichas de los jugadores, importadas de la plantilla publicada por el proveedor (`RosterEntryId`)
    o añadidas a mano; sin nombres repetidos. Una baja pasa a «De baja» (`SquadPlayerStatus.Left`, `leftPlayers` del
    detalle): conserva todo lo que hizo, no entra en nada nuevo y se puede reincorporar. Cada ficha puede estar
    **vinculada** a una cuenta de jugador (`PlayerId`); un jugador solo está vinculado a una plantilla a la vez.
  - `Visibility`: lo interno (actas internas, estadísticas, agenda, lesiones, vídeos) solo lo ven su club, su cuerpo
    técnico vigente y sus jugadores vinculados (`Squad.CanBeViewedBy`, `SquadAccess`), además del administrador. Nace
    **Private** (nadie de fuera puede pedir nada; el club sigue pudiendo dar pases) y el club o el primer entrenador
    puede hacerla **Public**, que no enseña nada a nadie: solo deja que otras cuentas pidan al club un pase de cada partido.
  - Cada `SquadPlayer` tiene un `InviteCode` personal de 12 caracteres, inicialmente vacío. Lo genera un técnico vigente
    para esa ficha (el club no da códigos). El jugador se da de alta solo con ese código (no escribe su nombre: la
    cuenta se llama como la ficha), se consume al vincular y se invalida al regenerarlo, dar de baja o cambiar el nombre
    de la ficha. No hay código compartido de plantilla.
- **Competition** (liga = categoría + grupo, con `Level`, `Tier`, `Group` y `SortOrder`) → **Season**;
  **Team**, **RosterEntry** (plantilla scrapeada), **Standing**.
  - **Una persona, varias fichas.** La web publica a algunos jugadores dos veces, con distinto identificador y nombre
    («Lucas Paredes» y «Lucas Paredes Rivera»). Lo publicado se guarda tal cual y se concilia al leer: `PersonName.
    SamePerson` (mismo nombre de pila, con diminutivos y apodos, y lo demás del nombre corto en el largo, en orden) y
    `RosterPeople.Group` juntan las fichas de la misma persona, y la plantilla, la ficha del jugador, el buscador y la
    importación a la plantilla interna trabajan con personas (`RosterSummary.PeopleAsync`). Manda la ficha que tocó
    el club y, si no, la del nombre más completo. No se juntan dos fichas que salen en la misma acta (son dos
    jugadores) ni una que encaja con dos distintas («Mateo García» con «Mateo García Martínez» y «Mateo García Mazo»).
  - **Dorsales.** `RosterEntry` no lleva dorsal: en estas categorías cambia de un partido a otro y el «number» de
    futbolasturiano.es no se mantiene (se repite entre compañeros). El de cada jornada es el de la línea del acta
    oficial de ese partido (`OfficialSheetLine.ShirtNumber`); `RosterSummary` cruza las fichas con las actas en dos
    pasadas (por nombre y, para lo que el nombre deja en el aire, con el dorsal que más ha llevado cada ficha en lo
    ya cruzado) y `ShirtNumberUsage` saca de ahí los dorsales que ha llevado cada jugador, del más usado al menos y
    con su porcentaje (`RosterEntryDto.ShirtNumbers`). Sin dorsal fijo que confirme, `SheetMatcher` también cruza las
    fichas de una sola palabra («Guzmán», «Ogbogbodu») con la única línea libre que la lleva, los apodos en
    cualquiera de los dos lados y un segundo apellido distinto si el nombre de pila y el primer apellido coinciden. La ficha del equipo los agrupa por número y la del jugador los
    enseña; el perfil interno (`SquadPlayerProfileDto.ShirtNumbers`) usa el del acta interna de cada partido y, si
    no se apuntó, el del acta oficial. `SquadPlayer.ShirtNumber` sigue siendo el habitual que pone el cuerpo técnico
    (ya no se importa de la plantilla publicada).
- **Match**: partido sincronizado del proveedor, con resultado y estado (mientras la liga no publica el resultado,
  el del acta oficial cerrada: ver *Acta pública*). Sabe calcular resultado y
  puntos desde el punto de vista de cada equipo. `OfficialRef` guarda su acta en la federación una vez localizada
  (también `Season.OfficialRef` y `Team.OfficialRef` con los códigos de asturfutbol.es).
- **OfficialMatchSheet**: copia del **acta oficial** de un partido (asturfutbol.es): árbitro, marcador, una línea por
  convocado de cada equipo (dorsal, titular, minuto de entrada y salida, minutos jugados, goles, goles de penalti y en
  propia puerta, amarillas, roja) y los sucesos en orden (goles, tarjetas, cambios). `Pending` mientras la federación
  no publique las alineaciones; `Provisional` con las alineaciones pero sin cerrar el árbitro el acta (sin goles,
  cambios ni tarjetas); `Available` una vez cerrada.
- **MatchVideo**: vídeo de un partido subido por el cuerpo técnico de una plantilla (archivo en el almacenamiento,
  parte del partido, estado de la compresión) y su análisis (`MatchVideoAnalysis`). No se vende: de fuera se ve con un
  pase del partido (ver *Licencias, pases y cobros*).
- **PlayerMatchPerformance**: una línea del acta por ficha y partido, registrada por un miembro del cuerpo técnico
  (`RecordedByCoachId`). `PerformancePolicy` decide quién puede registrarla (staff de la plantilla, partido de su
  temporada en el que juega su equipo, ya disputado) y `PerformanceStats.EnsureValid()` las reglas de los datos
  (minutos 0-120, coherencia tiros/tiros a puerta, dos amarillas ⇒ roja, sin minutos no hay acciones).
- **PerformanceRating**: la **nota** de cada línea se calcula solo con datos y se guarda al registrar el acta (también
  se recalcula si cambia la posición del jugador). Parte de 6,0 y suma o resta por bloques, con pesos según la posición
  (un gol vale más a un defensa que a un delantero; la portería a cero, sobre todo a porteros y defensas):

  | Bloque | Qué cuenta |
  |---|---|
  | Ataque | goles y tiros a puerta |
  | Creación | asistencias y pases clave |
  | Defensa | entradas, intercepciones; para defensas y medios, portería a cero (60' o más) y goles encajados |
  | Portería | paradas; para porteros, portería a cero y goles encajados |
  | Disciplina | −0,3 por amarilla; −1,5 si hay roja |
  | Resultado | victoria +0,4, empate +0,1, derrota −0,3, proporcional a los minutos |

  Escala 3,0-10,0 con un decimal; sin minutos no hay nota. Las notas manuales de versiones anteriores se vacían en la
  migración `ResetManualRatings` y la API las recalcula al arrancar (`RecalculateMissingRatingsCommand`).
- **Exercise**, **TrainingSession** y **MatchCallUp** (`Domain/Trainings`): la rutina semanal del cuerpo técnico.
  La **biblioteca de ejercicios** es de la plantilla (nombre, tipo, minutos, descripción, material); cada sesión guarda
  su **copia** de los ejercicios (`TrainingItem`, en orden), así que cambiar o borrar uno de la biblioteca no toca lo
  ya preparado. Una **sesión** tiene tipo (semana, pretemporada, recuperación, preparación del partido, otro), hora,
  duración (15-300 min), lugar y notas; al crearla con repetición semanal se genera una sesión por día hasta la fecha
  tope (como mucho 60), unidas por `SeriesId`. Toda la plantilla activa entra como «cuenta con venir»
  (`TrainingAttendance`): el jugador con cuenta contesta antes de que empiece si va o no podrá ir (con motivo), queda
  cuándo contestó (`RespondedAt`, que lo que apunte después el cuerpo técnico no borra) y el cuerpo técnico pasa lista
  (vino, faltó, con motivo). La lista con nombres es del cuerpo técnico y del club: al jugador le llega solo su línea y,
  de los demás, el recuento (`AttendanceCountsDto`: `players`, `answered`, `confirmed`, `injured` y `trials`, sin
  nombres). Los **jugadores a prueba** (`TrialPlayer`) son gente sin ficha que viene a entrenar: el
  cuerpo técnico los apunta por su nombre, los mete en las sesiones a las que vienen (una línea de asistencia con
  `TrialPlayerId` en vez de `SquadPlayerId`) y, si les **hace ficha** (`Promote`), pasan a la plantilla como
  `SquadPlayer` y sus líneas de prueba se quedan a nombre de la ficha. La **convocatoria** de un partido
  (`MatchCallUp`, una por plantilla y partido, solo mientras el partido no ha empezado) lleva una línea por jugador
  (`CallUpEntry`: convocado o no y su firma); en borrador solo la ven el cuerpo técnico y el club y al **publicarla** se
  avisa a toda la plantilla por la campanita: el convocado la firma, el que no va se da por enterado. No hay «no puedo»
  para los partidos: la convocatoria la emite el cuerpo técnico y lo que cambie se habla con él. Si después cambia, solo
  se avisa a quien entra o sale, y su firma anterior se borra. Los avisos (`Alert`) son ya de cualquier cuenta (club,
  técnico o jugador): un «falto al entrenamiento» llega al cuerpo técnico vigente y al club del equipo.
  Entrenamiento y partido nunca se mezclan: `SquadEventKind` (`Training`/`Match`) dice qué es cada cosa en la agenda
  (`GET /api/squads/{id}/agenda`, que alimenta el calendario con las dos y marca con `done` lo ya realizado), y los
  avisos de convocatoria se llaman `MatchCallUp`/`MatchNotCalledUp` (migración `MatchCallUpAlertKinds`, que renombra
  los guardados). Al entrenamiento se cita a toda la plantilla; la convocatoria es solo de partidos. La **citación** llega
  al jugador con cuenta como aviso `TrainingCall` (`TrainingCalls`): uno por serie al crearla, otro si una sesión cambia
  de día, hora o lugar y otro si se anula; cada uno resuelve el anterior de la misma sesión o serie. No se firma.
  Cada aviso lleva a su sitio: los de convocatoria y el de sanción del jugador, a «Mis convocatorias», la pestaña de su
  agenda que solo tiene partidos (`/mi-agenda/convocatorias`, `CallUps.PlayerLink`; `/mis-convocatorias`, la de los
  avisos de antes, sigue valiendo); los de entrenamiento, al calendario (`TrainingCalls.Link`). En los ajustes de las
  notificaciones (`PushKinds`) son tipos distintos: «Convocatorias de partido», «No convocado» y «Entrenamientos».
  Entrega de la convocatoria, como en un chat: cada línea lleva `SentAt` (un check: le llegó el aviso; solo con cuenta)
  y `SeenAt` (doble check verde: la abrió; firmarla también cuenta), con recuentos `sent`/`seen`. La app del jugador la
  marca vista al abrirla; el cuerpo técnico puede reenviarla a quien aún no la ha visto (migración `CallUpSeen`).
  En el frontal, la agenda de cada plantilla (calendario y «Lo próximo» con entrenamientos y partidos juntos) no es una
  pestaña de la plantilla: está en la **Agenda** del técnico (`/agenda?plantilla={id}`), en la del club y en la del
  jugador (`/mi-agenda`, la de su plantilla); el administrador la consulta en solo lectura con el botón «Agenda» de la
  plantilla (`/plantillas/{id}/agenda`). Los enlaces
  de los avisos (`/plantillas/{id}/agenda`, con `?sesion=` si son de un entrenamiento, y `/entrenamientos` en los viejos)
  siguen valiendo: el frontal los lleva a la agenda de cada cuenta. El panel del club y del técnico enseña lo próximo de
  cada plantilla.
- **Árbitros: «No votado».** `RefereeRating.Score` es opcional (migración `RefereeNoVote`): null es «No votado», la
  decisión del equipo de no puntuar, sin comentario pero con quién la tomó (club o técnico). Cuenta como contestado
  (sale de pendientes) y no entra en medias ni recuentos de notas (`noVotes` aparte). `PUT …/officials/{refereeId}/rating`
  admite `noVote: true`, y `POST /api/matches/{matchId}/officials/no-vote` lo aplica a todos los que falten. Los
  comentarios pasan por la lista de palabras prohibidas (`ForbiddenWord`, `ProfanityFilter`), que mantiene el
  administrador, y él puede retirar uno sin quitar la nota.
- **Datos del equipo y sugerencias**: `TeamMatchStats` guarda lo colectivo de un partido que no trae el acta pública
  (posesión, córners, tiros, fueras de juego, faltas, goles a balón parado; a favor y en contra). La temporada
  marca cada partido con `leg` (1 = ida, 2 = vuelta contra ese rival, por el orden de las jornadas de todo el
  calendario, tenga datos o no) para comparar con un rival concreto. `PerformanceSuggestion` es lo que un jugador
  propone corregir de su línea del acta, que decide su cuerpo técnico.
- **Lesiones** (`PlayerInjury`, en `Domain/Squads`): como mucho una abierta por jugador, con su tipo y, según el tipo,
  sitio del cuerpo, lado, grado y cómo se produjo (catálogos `InjuryTypeDefinition` y `BodySite`, que mantiene el
  administrador: lo que ya se usa se retira, no se borra), dónde se lesionó (partido o entrenamiento), el alta con su
  día, las recaídas enlazadas y pruebas e informes privados (`InjuryDocument`, en `InjuryDocuments:Directory`). Las ven
  el club, el cuerpo técnico y el administrador; cada jugador, solo las suyas (los documentos, nunca el administrador).
  Las abiertas pasan a la plantilla de la temporada nueva y las crónicas de futbolasturiano.es dejan posibles lesiones
  (`InjuryProposal`) que no cuentan hasta que el cuerpo técnico las registra.
- **Sanciones**: los partidos de suspensión de jugadores y cuerpo técnico (5.ª amarilla, doble amarilla, roja) se
  calculan al leer con las actas de cada partido (`SuspensionCalendar`) y, para quien nombra, manda lo que publica el
  comité de competición (`CommitteeResolution`). Un sancionado no se puede convocar ni apuntar en el acta interna
  (`callup.player_suspended`, `sheet.player_suspended`).
- **Licencias, pases y taquilla** (`AccountLicense`, `MatchPass`, `ClubPayout`, `PassTransaction`, `MatchAttendance`,
  `OwnMatch`): ver *Licencias, pases y cobros* y *Taquilla*.

## Casos de uso (endpoints)

| Método | Ruta | Caso de uso |
|---|---|---|
| GET | `/api/auth/invite/{code}` | Sin sesión: la ficha y la plantilla que hay detrás de un código personal vigente |
| GET | `/api/auth/registration-options`, `/api/auth/club-invitation/{code}` | Sin sesión: si el alta de un club exige invitación (beta cerrada) y para qué club es una invitación vigente |
| POST | `/api/auth/register` | Alta como jugador (con su código personal: queda vinculado a su ficha), cuerpo técnico (con el código de acceso del club: lo canjea y entra en su plantilla), club (con la invitación del administrador mientras dure la beta) o, jugador o entrenador, **sin club** (`independent = true`: sin código y con la prueba de la licencia individual). La contraseña va dos veces (`password` y `confirmPassword`) y tienen que coincidir |
| POST | `/api/auth/login` | Login: token de acceso de 15 minutos (`Jwt:ExpirationMinutes`) y la cookie HttpOnly que renueva la sesión (SameSite=Strict, solo para `/api/auth`, nunca en el cuerpo). `rememberMe` (por defecto `true`): 30 días sin usarla (`Jwt:RefreshDays`); con `false`, la cookie se borra al cerrar el navegador y la sesión acaba tras `Jwt:SessionHours` sin usarse. El alta y el cambio de contraseña dejan también la cookie |
| POST | `/api/auth/refresh` | Sin cuerpo ni token, con la cookie: token de acceso nuevo, la cuenta al día y otra cookie (rotación). La anterior se acepta `Jwt:RefreshGraceSeconds` más (dos pestañas a la vez); usarla después cierra la sesión entera (copia robada). Sin sesión que renovar (caducada, cerrada, otra contraseña), 204 y la cookie fuera, nunca 401. Ninguna sesión pasa de `Jwt:RefreshMaxDays`; como mucho `Jwt:MaxSessionsPerUser` abiertas por cuenta (se cierra la que lleva más sin usarse). El administrador no renueva |
| POST | `/api/auth/logout` | Cierra en el servidor la sesión de la cookie (o la del token de acceso si no llega) y borra la cookie; también con el token caducado. Siempre 204 |
| GET / PUT | `/api/auth/password` | Cuándo se cambió y si ya se puede / cambiarla (como mucho una vez cada 24 horas): la actual, la nueva y la nueva otra vez (`confirmNewPassword`); cierra todas las sesiones de la cuenta (también las que se renovaban solas en otros dispositivos) y abre una nueva para esta |
| POST | `/api/auth/password/forgot` | Sin sesión, «¿Has olvidado tu contraseña?»: si el email es de una cuenta de club, cuerpo técnico o jugador (el administrador no: su contraseña es la de la configuración), le llega un correo con el enlace `{Email:WebUrl}/contrasena-nueva#token`, que vale 1 hora y una sola vez. Siempre 202, exista o no la cuenta: el correo sale por detrás (*Correo*). A una cuenta le llega como mucho un enlace cada 2 minutos y 5 al día (lo demás no se manda, con la misma respuesta); desde una IP se piden 5 cada 15 minutos (429 con `Retry-After`). 503 `email.unavailable` si el correo no está configurado |
| POST | `/api/auth/verify` | Sin sesión, con el token del enlace `{Email:WebUrl}/verificar-cuenta#token` (en el cuerpo): verifica la cuenta (club, técnico o jugador) desde ese momento y devuelve su tipo, su nombre y desde cuándo (si ya lo estaba, la fecha de entonces). 409 `auth.verification_link_invalid` si ha caducado (7 días) o la contraseña ha cambiado después; cuenta en el límite por IP de `/password/reset` |
| POST | `/api/auth/verification` | La propia cuenta, sin verificar: le vuelve a mandar el correo con el enlace para verificarla (*Verificar la cuenta*) y devuelve a qué correo. Como mucho uno cada 2 minutos y 5 al día (409 `auth.verification_too_soon`); 409 `auth.already_verified` si ya lo está; 503 `email.unavailable` sin correo configurado |
| POST | `/api/auth/password/reset/check` | Sin sesión: si el enlace aún vale, sin gastarlo, y el email de su cuenta. El token va en el cuerpo, nunca en la dirección (que acaba en los registros). 409 `auth.reset_link_invalid` si ha caducado, ya se ha usado o la contraseña ha cambiado después de pedirlo |
| POST | `/api/auth/password/reset` | Sin sesión, con el token: la contraseña nueva dos veces (`newPassword`, `confirmNewPassword`) con las reglas del alta. Gasta el enlace (cambia la `SecurityStamp`), desbloquea la cuenta, cuenta como cambio de contraseña (el siguiente desde la cuenta, a las 24 horas), cierra todas sus sesiones (`AuthSessions` y la gente en sesión) y no abre ninguna; al correo llega el aviso del cambio. No toca la cookie de este navegador, que puede ser de otra cuenta. 204; 409 si el enlace ya no vale; 20 intentos cada 15 minutos por IP, contando los de `/reset/check` |
| GET | `/api/auth/me` | Cuenta autenticada: jugador con su plantilla; técnico con sus plantillas y nombramientos; club con sus equipos y nombramientos; y desde cuándo está verificada (`verifiedAt`, null mientras no acepte el correo). Es también la comprobación de la sesión guardada: sin una sesión de cuenta que valga responde 204, nunca 401 |
| POST | `/api/admin/teams/{id}/crest` | Administrador: importar desde una URL (`{ "url": ... }`) el escudo de un equipo, pensado para los que no lo tienen (nunca de asturfutbol.es; png, jpg, gif, webp o svg, hasta 2 MB) |
| GET | `/api/clubs/catalog?search=` | Catálogo de clubes del proveedor (equipos agrupados, si ya tienen cuenta y desde cuándo están verificados); de aquí sale el nombre del alta. Público |
| GET | `/api/clubs/me` | El club: equipos vinculados (y los filiales que puede añadir), nombramientos (el código solo mientras está pendiente) y desde cuándo está verificado (`verifiedAt`) |
| POST / DELETE | `/api/clubs/me/teams[/{teamId}]` | Añadir a la licencia del club un filial que aparece después (solo del mismo club del catálogo: si no, 422 `club.team_not_filial`) / quitarlo |
| POST | `/api/clubs/me/teams/{teamId}/squad` | El club abre la plantilla de su equipo en una temporada (la crea con las fichas publicadas si no existe), para consultarla |
| PUT | `/api/clubs/me/teams/{teamId}/crest` | El club cambia el escudo de uno de sus equipos (multipart `file`, hasta 2 MB) |
| PUT | `/api/clubs/me/teams/{teamId}/pitch` | El club apunta las medidas del terreno de juego de su equipo (`lengthM` 60-130, `widthM` 35-90; los dos a `null` para quitarlas): con ellas el analizador de vídeo calibra el campo |
| GET / POST / PUT / DELETE | `/api/clubs/me/teams/{teamId}/roster[/{entryId}]`, `…/roster/{entryId}/photo` | El club consulta una ficha de la plantilla publicada con sus actas, añade, corrige o retira fichas (lo que toca el club no lo sobrescribe el proveedor; las del proveedor retiradas se ocultan) y les pone foto |
| GET | `/api/matches/{id}/preview` | Previa de cualquier partido para el club (con su licencia) y el entrenador (con la de su club o la individual); nunca para jugadores. Probabilidades (Poisson sobre goles a favor/en contra, fuerza de cada equipo y ventaja local) con razones, forma, balance local/visitante, jugadores en forma y disciplina del rival según las actas oficiales |
| POST | `/api/clubs/me/appointments` | Nombrar a un técnico para un equipo y la temporada en curso → código de acceso |
| PUT / DELETE | `/api/clubs/me/appointments/{id}` | Acortar o prorrogar la validez / revocar (el técnico sale del staff) |
| POST | `/api/coaches/me/appointments/redeem` | Técnico con cuenta (también uno sin club): canjear otro código (nueva temporada, otro equipo) |
| GET | `/api/coaches/{id}`, `/api/coaches/{id}/photo` | Perfil de un técnico (historial de equipos y temporadas por sus nombramientos, desde cuándo está verificado: `verifiedAt`) y su foto; el propio técnico la sube o la quita con `PUT / DELETE /api/coaches/me/photo` |
| GET | `/api/squads/mine` | Plantillas con nombramiento vigente del técnico autenticado |
| GET | `/api/squads/{id}` | Detalle: staff, fichas y bajas (`leftPlayers`). Solo para su club, su cuerpo técnico, sus jugadores vinculados y el administrador, aunque sea pública; `canManage` (cambiarla: el cuerpo técnico vigente), `canSupervise` (verlo todo: también el club) y los códigos personales solo para el cuerpo técnico |
| POST / PUT / DELETE | `/api/squads/{id}/players[/{squadPlayerId}]` | Añadir, modificar y dar de baja fichas («De baja»); `POST …/players/{squadPlayerId}/reinstate` la reincorpora con su historial |
| POST | `/api/squads/{id}/players/import` | Importar las fichas publicadas por el proveedor que falten (las que causaron baja no vuelven) |
| PUT | `/api/squads/{id}/visibility` | El club o el cuerpo técnico abre la plantilla a solicitudes de pases (`Public`) o la cierra (`Private`) |
| PUT | `/api/squads/{id}/call-up-size` | A cuántos se convoca siempre (7-30) o `null` para preguntarlo en cada convocatoria |
| POST | `/api/squads/{id}/players/{squadPlayerId}/invite-code` | Técnico vigente: generar o renovar el código personal de esa ficha (el club no da códigos) |
| GET | `/api/squads/{id}/matches` | Partidos del equipo con el número de líneas registradas en cada acta |
| GET / PUT | `/api/squads/{id}/matches/{matchId}/sheet` | Consultar / registrar el acta interna de un partido (idempotente; `played = false` borra la línea). Para quien la escribe y con el acta oficial cerrada, cada jugador trae `official` (titular, minutos, goles con los de penalti, amarillas y roja, la de la doble amarilla incluida) para precargarla, y `officialUnmatched` las líneas de la oficial que jugaron sin ficha; sin cerrar, a otra cuenta o sin acta, `null` |
| PUT / GET | `/api/squads/{id}/matches/{matchId}/team-stats`, `/api/squads/{id}/team-stats` | **Datos del equipo** en un partido (posesión, córners, tiros, fueras de juego, faltas, goles a balón parado, a favor y en contra) / en la temporada, cada partido con su `leg` (ida o vuelta contra ese rival) |
| GET / POST | `/api/squads/{id}/matches/{matchId}/video-analysis` | **Del vídeo**: estado del análisis de cada vídeo de la plantilla en el partido, su calidad y la propuesta (los dos equipos detectados y los jugadores seguidos) / analizar o volver a analizar. Lo leen el cuerpo técnico, el club y el administrador; lo pide el cuerpo técnico. `…/video-analysis/stamp` es su huella ligera, para seguirlo en directo |
| POST | `/api/squads/{id}/matches/{matchId}/video-analysis/apply` | Volcar al acta interna lo aceptado de la propuesta (datos de equipo marcados y jugadores seguidos asignados a fichas); 409 `video_analysis.overwrite` si pisa datos sin `overwrite = true` |
| GET | `/api/squads/{id}/matches/{matchId}/video-analysis/crops/{tracklet}` | Recorte (JPEG) de un jugador seguido (o, identificado por el dorsal, en el que mejor se le leyó), para reconocerlo |
| POST | `/api/squads/{id}/matches/{matchId}/video-analysis/cancel`, `…/pause`, `…/resume` | Cancelar lo que está en cola, analizándose o en pausa (`videoId` opcional: sin él, todos los vídeos del partido; 409 `video_analysis.not_active` si no hay nada), pausarlo (el analizador espera donde va, sin perder nada) o reanudarlo. Cuerpo técnico |
| GET | `/api/squads/{id}/matches/{matchId}/sheet/comparison` | **Comparador**: acta interna frente a la oficial guardada en SQL, jugador a jugador, con las discrepancias. `refresh` no fuerza descargas |
| GET | `/api/squads/{id}/season-table`, `/api/squads/{id}/discipline` | Temporada de cada jugador (por partido, el acta interna o, si no hay, la oficial) y apercibidos y sancionados para el próximo partido, también del cuerpo técnico |
| GET | `/api/squads/{id}/stats` | Estadísticas de temporada de cada jugador y su impacto en los resultados |
| GET | `/api/squads/{id}/players/{squadPlayerId}/profile` | Ficha para gráficos: serie partido a partido con el desglose de la nota, perfil por 90' y media/máximo de la plantilla |
| GET | `/api/squads/{id}/players/{squadPlayerId}/league?as=` | **En la liga**: el jugador frente a los de su puesto (o el de `as`) con 90' o más de su plantilla y de las abiertas a solicitudes: las cifras del puesto por 90', el acierto en el pase, los goles encajados del portero, la nota y los minutos, cada una con media, mejor, percentil y puesto. `peers`: con quién compararlo uno a uno, sus compañeros del puesto y, de las plantillas abiertas, quien ha hecho público su perfil (del resto solo cuentan las medias). Misma visibilidad que la ficha |
| GET | `/api/squads/{id}/timeline` | Evolución del equipo: resultado, puntos acumulados, nota media y mejor nota de cada partido |
| GET / POST / PUT / DELETE | `/api/squads/{id}/injuries[/{injuryId}]`, `…/{injuryId}/close`, `…/reopen`, `…/relapse`, `…/{injuryId}/documents[/{documentId}]` | **Lesiones**: registrar (también desde una posible lesión), corregir, dar el alta con su día, deshacerla, recaída enlazada, borrar, y adjuntar, abrir o quitar pruebas e informes (PDF o imagen, hasta 15 MB y 10 por lesión). Escribe el cuerpo técnico |
| GET | `/api/squads/injury-types`, `/api/squads/body-sites`, `/api/squads/{id}/injury-occasions`, `/api/squads/{id}/players/{squadPlayerId}/injuries`, `/api/squads/{id}/matches/{matchId}/injuries` | Catálogos de tipos de lesión y de sitios del cuerpo, partidos y entrenamientos en que se pudo lesionar, historial de un jugador en el club y lesiones de un partido |
| GET / POST | `/api/squads/{id}/injury-proposals[/{proposalId}/dismiss]` | Posibles lesiones sacadas de las crónicas de los partidos / descartar una; ninguna es una lesión hasta que se registra |
| GET / POST | `/api/squads/{id}/suggestions[/{suggestionId}/resolve]` | Sugerencias de los jugadores sobre su línea del acta / aprobar (se escribe en el acta) o rechazar. Decide el cuerpo técnico |
| GET | `/api/trainings/catalog` | Tipos de entrenamiento y de ejercicio con sus etiquetas y los límites (duración, ejercicios por sesión, sesiones por serie) |
| GET / POST / PUT / DELETE | `/api/squads/{id}/exercises[/{exerciseId}]` | **Biblioteca de ejercicios** de la plantilla (nombre, tipo, minutos, descripción, material); borrar uno no toca las sesiones que ya lo tenían |
| GET | `/api/squads/{id}/trainings?from=&to=` | **Entrenamientos** entre dos días: tipo, hora, duración, ejercicios, recuento de asistencia y la línea de quien mira |
| GET | `/api/squads/{id}/trainings/attendance?from=&to=` | Entrenamientos hechos por cada jugador: a cuántos le tocaba ir, a cuántos vino y a cuántos faltó (y en cuántos avisó), su porcentaje y los minutos entrenados |
| POST | `/api/squads/{id}/trainings` | Preparar un entrenamiento con sus ejercicios; con `repeatWeekdays` y `repeatUntil` crea una sesión por cada día (serie semanal, `seriesId`) |
| GET / PUT / DELETE | `/api/squads/{id}/trainings/{sessionId}[?series=true]` | Detalle, cambiar datos y borrar (con `series`, también las posteriores de la serie). En el detalle, el cuerpo técnico y el club reciben la lista entera (`attendance`, con `respondedAt` de quien ha contestado); el jugador, solo su línea y el recuento (`counts`: jugadores, han contestado, van, lesionados y a prueba) |
| PUT | `/api/squads/{id}/trainings/{sessionId}/items` | Los ejercicios de la sesión, en orden (copias de la biblioteca o sueltos) |
| PUT | `/api/squads/{id}/trainings/{sessionId}/attendance` | Pasar lista: cuenta con venir, avisa de que falta, vino o faltó, con motivo; cada línea es de una ficha (`squadPlayerId`) o de un jugador a prueba (`trialPlayerId`) |
| POST / DELETE | `/api/squads/{id}/trainings/{sessionId}/trial-players[/{trialPlayerId}]` | Apuntar a un **jugador a prueba** a la sesión (uno conocido por `trialPlayerId` o uno nuevo por `fullName`) / quitarlo de ella |
| GET / POST / PUT / DELETE | `/api/squads/{id}/trial-players[/{trialPlayerId}]` | Los jugadores a prueba de la plantilla (nombre, notas, en cuántas sesiones están y a cuántas vinieron); el que ya tiene ficha no se borra |
| POST | `/api/squads/{id}/trial-players/{trialPlayerId}/promote` | **Hacerle ficha**: alta en la plantilla con su nombre (posición y dorsal opcionales); sus asistencias de prueba pasan a la ficha |
| GET | `/api/squads/{id}/agenda?from=&to=` | **Agenda** para el calendario: entrenamientos (`Training`) y partidos (`Match`, con su convocatoria), cada uno con `done` si ya se ha realizado |
| GET | `/api/squads/{id}/grounds` | Campos de los partidos de la liga de la plantilla, con su dirección y su punto en el mapa si se han encontrado en OpenStreetMap |
| GET | `/api/squads/{id}/callups` | **Convocatorias** de la plantilla con sus recuentos (los borradores, solo para el cuerpo técnico y el club) |
| GET / PUT | `/api/squads/{id}/matches/{matchId}/callup` | La convocatoria de un partido: quién va, cita y notas; `publish` la publica y avisa a toda la plantilla (al que va y al que no); después solo se avisa a quien le cambia. `…/callup/stamp` es su huella ligera, para seguirla en directo |
| POST | `/api/squads/{id}/matches/{matchId}/callup/resend` | Reenvía la convocatoria enviada a los jugadores con cuenta que aún no la han abierto |
| GET / POST | `/api/matches/{matchId}/reschedule[/stamp]` | **Cambio de horario** de un partido (la cuenta del club o un técnico vigente de uno de los dos equipos; el administrador solo lee): la solicitud abierta con su conversación, las anteriores y si se puede pedir una; `POST` la abre con la primera propuesta. `…/stamp`, su huella. Ver *Cambios de horario* |
| POST | `/api/matches/{matchId}/reschedule/{rescheduleId}/proposals`, `/accept`, `/end`, `/cancel`, `/messages`, `/send`, `/presented` | Proponer otra fecha y hora, aceptar la del otro equipo (`confirmed: true`; si su ámbito tiene correo de la federación, se le manda), retirarla o rechazarla, anular el acuerdo, escribir al otro equipo, mandar el acuerdo a la federación y apuntar que se ha presentado a mano |
| GET | `/api/reschedules/mine` | Cambios de horario de los equipos del club o del técnico: los abiertos y los cerrados en los últimos 14 días, primero los que esperan su respuesta |
| GET / PUT | `/api/admin/federation-contacts[/{territoryId}]` | Administración: el correo de la federación de cada ámbito, al que van los cambios de horario acordados (vacío lo quita) |
| GET | `/api/players/me/trainings`, `/api/players/me/trainings/attendance` | Jugador: sus próximos entrenamientos con su estado de asistencia / los que ha hecho, de una temporada o de todas |
| PUT | `/api/players/me/trainings/{sessionId}/absence` | Jugador: contesta antes de que empiece que va (`willMiss: false`, también «al final sí») o que no podrá ir (`willMiss: true`, motivo); queda cuándo contestó. Si no va, el cuerpo técnico y el club reciben el aviso |
| GET | `/api/players/me/callups` | Jugador: las convocatorias publicadas que le tocan (las de los partidos que quedan y la última semana) |
| PUT | `/api/players/me/callups/{callUpId}/response` | Jugador: firma la convocatoria (`Confirmed` si va convocado; `Acknowledged` si no). Sin «no puedo» ni notas: eso se habla con el cuerpo técnico, que es quien la emite |
| PUT | `/api/players/me/callups/{callUpId}/seen` | Jugador: la ha abierto (doble check para el cuerpo técnico); solo cuenta la primera vez |
| GET | `/api/alerts` | Avisos de la campanita de la cuenta (club, técnico o jugador); `POST /api/alerts/{alertId}/read` y `POST /api/alerts/read` los marcan leídos, y `POST /api/alerts/seen` deja de contar como nuevos los que ya se han enseñado |
| GET | `/api/push` | Ajustes de las notificaciones push de la cuenta (club, técnico o jugador): si están disponibles y la clave pública, los tipos de aviso que le pueden llegar (cada uno activado o silenciado) y sus dispositivos. Lo silenciado sigue llegando a la campanita |
| GET | `/api/push/config` | Sin sesión: si el servidor manda notificaciones (tiene claves VAPID) y su clave pública. La usa también el service worker cuando el navegador cambia la suscripción por su cuenta |
| POST | `/api/push/devices` | Activa las notificaciones en este navegador con su suscripción (`endpoint`, `p256dh`, `auth`) y un nombre («Chrome en Android»). Solo servicios push de `WebPush:AllowedHosts`; un navegador recibe las de una sola cuenta, la última que las activa. `POST /api/push/devices/check` dice al entrar de quién es la suscripción (`Mine`; `Released` si era de otra cuenta, que la pierde; `Unknown`) y `DELETE /api/push/devices/{id}` quita uno de sus dispositivos |
| PUT | `/api/push/kinds` | Activa o silencia un tipo de aviso (`kind`, `enabled`) en todos los dispositivos de la cuenta |
| POST | `/api/push/test` | Manda una notificación de prueba a la suscripción de este navegador (`endpoint`, de la cuenta): si ha llegado y si el servicio push la ha dado por muerta (se quita) |
| POST | `/api/push/unsubscribe` | Sin sesión (al salir, el token puede haber caducado): quita la suscripción con su `endpoint` y su secreto (`auth`). Siempre 204 |
| POST | `/api/push/renew` | Sin sesión: el service worker (`pushsubscriptionchange`) cambia la suscripción anterior, con su secreto, por la nueva. Siempre 204 |
| GET | `/api/players/me/invite/{code}` | Cuenta de jugador sin plantilla: solo la ficha asociada al código personal; nunca la plantilla completa |
| POST / DELETE | `/api/players/me/squad` | Cuenta ya existente (también una sin club): vincularse con `{ "inviteCode": "..." }` (un solo uso, sin elegir ficha; la cuenta toma el nombre de la ficha) / desvincularse |
| GET | `/api/players/me/dashboard` | Panel del jugador: individual, impacto en el equipo, comparativa con la liga |
| GET | `/api/players/me/performances` | Actas en las que aparece el jugador |
| GET / POST | `/api/players/me/suggestions` | Jugador: sus sugerencias / proponer corregir (o crear) su línea del acta de un partido, con un mensaje; una pendiente por partido |
| PUT / DELETE | `/api/players/me/photo`, `PUT /api/players/me/public-profile` | Jugador: su foto (manda sobre la que ponga el club) y si su perfil completo lo ve cualquier cuenta con sesión o solo su club y su plantilla; `GET /api/players/{id}/photo` la sirve a quien puede verla |
| GET / POST | `/api/follows` | **Seguimiento** (jugador o entrenador con licencia, con club o sin él): equipos y jugadores que sigue, con sus próximos partidos, sus números de las actas oficiales y su nota / seguir uno (hasta 100: 409 `follow.limit`) |
| GET | `/api/follows/targets` | Qué sigue la cuenta y si puede seguir (para los botones «Seguir»; `canFollow = false` a club, administrador o sin licencia) |
| PUT | `/api/follows/{followId}/note` | Cambiar su nota (hasta 2.000 caracteres; solo la ve quien sigue) |
| DELETE | `/api/follows/{followId}` | Dejar de seguir (la nota se borra con el seguimiento) |
| GET / POST / PUT / DELETE | `/api/coaches/me/exercises[/{exerciseId}]` | **Biblioteca propia** del entrenador, con club o sin él; borrar uno no toca las sesiones que lo usaban |
| POST | `/api/coaches/me/exercises/copy-to-squad`, `/api/coaches/me/exercises/copy-from-squad` | Copiar ejercicios a la biblioteca de una plantilla de cuyo cuerpo técnico vigente forma parte o traerlos de ella (los que ya están, mismo nombre y tipo, no se repiten) |
| GET / POST | `/api/coaches/me/planner` | **Planificación propia**: sus sesiones entre `from` y `to` (como mucho 120 días) / planificar una (con ejercicios, dura lo que suman) |
| GET / PUT / DELETE | `/api/coaches/me/planner/{sessionId}` | Una sesión planificada: detalle, cambios (también después de la fecha) y borrado; `PUT …/items` cambia sus ejercicios |
| GET | `/api/seasons` | Temporadas de la app, con la actual marcada (la elegida viaja en `X-Season`) |
| GET | `/api/competitions` | Ligas disponibles por ámbito, nivel, categoría y grupo, con su temporada |
| GET | `/api/competitions/{id}/matchdays/current`, `/api/competitions/{id}/matchdays/{n}` | Partidos de la jornada en curso (o la próxima) o de cualquier otra, con la lista de jornadas y sus fechas |
| GET | `/api/teams?competitionId=`, `/api/teams/{id}`, `/api/teams/{id}/matches` | Equipos de una liga, ficha con plantilla publicada y estado de su plantilla en la plataforma, calendario; la lista y la ficha llevan `clubVerifiedAt` (desde cuándo está verificado el club del equipo, null si no lo está), y en la ficha los jugadores de la plantilla y el cuerpo técnico con cuenta verificada, su `verifiedAt` |
| GET | `/api/teams/{id}/roster/{entryId}`, `…/roster/{entryId}/photo` | Ficha de un jugador de la plantilla publicada con sus partidos según las actas oficiales (el perfil completo, solo para su club y su plantilla o si es público) y la foto que le puso el club |
| GET | `/api/teams/{id}/crest` | Escudo guardado; `crestUrl` apunta aquí cuando existe y, con `size`, da una miniatura PNG de 64, 128 o 192 px sin el fondo blanco pintado alrededor. Público |
| GET | `/api/matches/{id}` | Detalle con el acta interna de cada plantilla y sus datos del equipo: los ven los de dentro con licencia y quien tenga un pase del acta de ese partido, este sin las notas del cuerpo técnico; si no, llega vacía con `visible = false` |
| GET | `/api/matches/{id}/official-sheet` | Acta oficial de la federación (o `NotPlayed` / `Pending` / `Provisional` / `Fetching` / `Unavailable`); con `Provisional` (sin cerrar por el árbitro), `nextCheckAt`: desde cuándo se vuelve a pedir; público |
| GET | `/api/matches/{id}/videos`, `/api/matches/{id}/videos/progress?id=` | Vídeos del partido con el acceso del usuario a cada uno y su estado de compresión (`status`, `progress`, tamaño original) / solo el estado y el avance de unos vídeos, en una consulta |
| — | `/media/squads/{id}/matches/{matchId}/video/uploads`, `/media/squads/{id}/video-uploads/{uploadId}/…`, `/media/videos/{id}/ticket`, `/media/videos/{id}/stream?ticket=`, `/media/videos/{id}/download-ticket`, `/media/videos/{id}/download?ticket=`, `DELETE /media/videos/{id}`, `POST`/`GET /media/videos/{id}/views`, `/media/squads/{id}/video-space`, `/media/clubs/me/storage[/check]` | **Servicio de vídeo** (otro proceso, mismo token): subida por trozos, tickets, reproducción y descarga por rangos (206), borrado, visualizaciones (apuntar una y quién lo ha visto) y espacio de vídeo del club. Ver *Vídeos de partido* |
| GET | `/api/league/table?competitionId=` | Clasificación de una liga (sin parámetro, la de la plantilla del usuario) |
| GET | `/api/league/predictions`, `/api/league/predictions/evolution` | Previsor de resultados de una liga (campeón, ascenso, promoción, descenso y cada puesto, por simulación) y su evolución jornada a jornada. Público |
| GET | `/api/referees/categories[/{category}]`, `/api/referees/{refereeId}`, `/api/referees/pending` | Árbitros por categoría, ficha de un árbitro con sus notas y equipos arbitrales que la cuenta tiene por puntuar |
| GET / PUT / POST | `/api/matches/{id}/officials`, `…/officials/{refereeId}/rating`, `…/officials/no-vote` | Equipo arbitral de un partido / puntuar a uno (0-10, comentario opcional) o «No votado», en nombre del club o del cuerpo técnico; `POST /api/referees/comments/check` comprueba antes el comentario |
| GET | `/api/search?q=` | Buscador: ligas, equipos, clubes con cuenta, jugadores de las plantillas publicadas, partidos y las plantillas internas que la cuenta puede ver; clubes y equipos de un club verificado llevan `verifiedAt` (los de un club sin verificar, la etiqueta «Club en Atilen»), y también los jugadores y técnicos con su cuenta verificada |
| GET / POST | `/api/cookies`, `/api/cookies/consent`, `/api/analytics/events` | Cookies y analítica propia (ver *Cookies y analítica propia*) |
| GET / POST / DELETE | `/api/squads/{id}/matches/{matchId}/passes[/{passId}]` | **Pases** de un partido jugado (los ven el club y el cuerpo técnico; los dan y revocan el club y el primer entrenador): generar (acta, vídeo o los dos y, si se quiere, la descarga; con `sendTo`, mandado a una cuenta), ver los generados y revocar. Ver *Licencias, pases y cobros* |
| GET | `/api/squads/{id}/pass-recipients?q=` | Club o cuerpo técnico: a qué cuenta puede mandar un pase de esa plantilla (desde 2 letras; hasta 20). Ver *Pases* |
| GET / POST / DELETE | `/api/passes/mine`, `/api/passes/requests[/{requestId}]`, `/api/passes/{code}[/redeem]` | Mis pases (los canjeados, los que tiene por canjear —de sus solicitudes aprobadas y los que le han mandado— y sus solicitudes); pedir al club el acceso a un partido jugado de una plantilla pública / retirar la petición; ver un pase (qué abre y quién lo da: el club o, solo a la cuenta a la que se lo mandó, el técnico) y canjearlo (si tiene precio, se cobra) |
| GET | `/api/passes/given`, `/api/passes/giveable` | Club o cuerpo técnico: los pases que ha dado (si se han canjeado, quién y cuándo) y de qué partidos puede darlos, para «Mis pases» y «Pases del club». Ver *Pases* |
| GET / POST / PUT | `/api/clubs/me/passes/requests[/{requestId}/approve, /{requestId}/reject]`, `/api/clubs/me/passes/prices[/squads/{squadId}/matches/{matchId}]`, `/api/clubs/me/passes/earnings` | Club: solicitudes recibidas (aprobar genera el pase para quien lo pidió), precios por defecto del acta y del vídeo y el propio de un partido, y ventas |
| GET / POST | `/api/clubs/me/payouts`, `/api/clubs/me/payouts/account` | Club: saldo, cobros y movimientos; alta de la cuenta de cobro en la pasarela; «Cobrar» (`POST`) todo el saldo |
| GET / PUT / DELETE | `/api/clubs/me/attendance[/matches/{matchId}]`, `/api/clubs/me/attendance/export` | **Taquilla** (solo la cuenta de club, con su licencia vigente): los partidos en casa de sus equipos en la temporada (los de liga y los propios, con `own`) con lo apuntado de cada uno; apuntar o corregir a mano con la taquilla cerrada (con `stamp`: 409 `attendance.changed` si ha entrado algo entretanto), borrarla y exportarla (toda la temporada o, con `matchId` repetido, solo esos partidos). Ver *Taquilla* |
| POST / PUT / DELETE | `/api/clubs/me/attendance/own-matches[/{id}]` | **Partidos propios** de la taquilla (amistoso, copa, torneo u otro, los que no trae la liga): añadirlo, cambiarlo y borrarlo con su taquilla; con la taquilla abierta, 409 `own_match.box_office_open`. Devuelven su fila de la taquilla. Ver *Taquilla* |
| GET / PUT / POST / DELETE | `/api/clubs/me/attendance/matches/{matchId}/box-office[/stamp, /tickets, /open, /entries, /close, /door-link]` | **Taquilla en directo** de la cuenta del club: verla (con `deviceId`) y su huella, tipos de entrada y precios, abrirla el día del partido (o volver a abrirla), apuntar los toques de la puerta, cerrarla y sacar o quitar el enlace de la puerta |
| GET / POST | `/api/box-office/{token}[/stamp, /open, /entries, /close]` | **Taquilla con el enlace de la puerta**, sin cuenta: solo la de ese partido; abrirla (solo si nadie la ha abierto), apuntar y cerrarla. Vale hasta el final del día siguiente al del partido |
| GET | `/api/clubs/me/agenda?from=&to=[&teamId=]` | **Agenda del club** (solo la cuenta de club, con su licencia vigente): entrenamientos y partidos de las plantillas de todos sus equipos en la temporada que se ve, cada uno con su equipo y su plantilla; como mucho 120 días |
| GET | `/api/licensing/plans` | Precios de las licencias (club, técnico e individuales de jugador y de entrenador), la prueba y la pasarela en uso. Público |
| GET | `/api/licensing/status` | Licencia de la cuenta: la de los clubes de sus equipos, si puede usar sus herramientas propias (`accountLicensed`) y, jugador o entrenador, su licencia individual (`individual`, con `coveredByClub`) |
| GET / POST / PUT | `/api/licensing/club[/checkout, /renewal, /staff-seats, /storage-packs, /renewal/cancel, /renewal/resume]` | **Licencia del club**: contratarla, facturación mensual o anual, licencias de técnico, ampliaciones del espacio de vídeo, cancelar o reactivar la renovación |
| GET | `/api/licensing/me` | Jugador o entrenador: su **licencia individual** (la primera vez estrena la prueba) |
| POST | `/api/licensing/me/checkout` | Contratarla por meses o por años (409 si ya le cubre un club): devuelve la URL de la pasarela; con prueba o periodo pagado, hoy no se cobra nada |
| POST | `/api/licensing/me/checkout/{sessionId}/confirm` | Confirmar el pago de la licencia individual (409 si aún no está pagado; repetirlo no cambia nada) |
| PUT | `/api/licensing/me/renewal` | Pasar a mensual o anual desde la próxima renovación (durante la prueba, ya) |
| POST | `/api/licensing/me/renewal/cancel`, `/api/licensing/me/renewal/resume` | Cancelar la renovación (vale hasta el final de lo pagado o de la prueba) / reanudarla mientras sigue vigente |
| GET / POST | `/api/licensing/checkout/{sessionId}[/confirm, /simulate]`, `/api/licensing/stripe/webhook` | Un pago: detalle, confirmación al volver de la pasarela, pago en la pasarela simulada (`Licensing:Provider = mock`) y avisos de Stripe |
| POST | `/api/admin/login` | Sesión del administrador (rol `Admin`); su token abre todo `/api/admin/*`. En publicación devuelve el reto MFA en vez del token |
| POST | `/api/admin/login/mfa` | Segundo paso del administrador en publicación: billete + código de Microsoft Authenticator → token |
| GET | `/api/admin/jobs` | Trabajos en segundo plano, historial de ejecuciones, contadores de cada web y últimas llamadas |
| POST | `/api/admin/jobs/{job}/run` | Lanzar ya un trabajo con horario (409 si está en marcha, desactivado o es externo, o si es de los que descargan y el bloqueo de los datos reales lo tiene otro entorno); con la federación en pausa, las actas quedan pedidas para cuando acabe (`pause` en la respuesta) |
| PUT | `/api/admin/jobs/runs/review` | Errores de unas ejecuciones (hasta 200) vistos (`seen`), solucionados (`solved`) u otra vez pendientes (`null`); dejan de salir en ámbar en /jobs |
| DELETE | `/api/admin/jobs/runs/{runId}` | Borrar una ejecución del historial (409 si sigue en marcha); sus llamadas siguen en el registro |
| GET | `/api/admin/live-downloads` | En directo: todos los trabajos con su avance y lo último que han tocado, la sincronización de las ligas y la cola de actas (cada fila terminada, como está ahora su acta: `provisional` si el árbitro aún no la ha cerrado, con la última consulta y la próxima) |
| GET | `/api/admin/presence?q=` | Gente en sesión: las cuentas con la web abierta en los últimos 30 minutos (nombre, email, equipos, página, dispositivo, en línea o inactivo), con búsqueda |
| POST/DELETE | `/api/presence` | Latido de la sesión (la web lo manda cada minuto con la página en la que está; devuelve la huella de los avisos para que la campanita solo los pida si cambian) y fin de la sesión al salir; vive en memoria, no se guarda. Sin una sesión de cuenta que valga, 204 |
| GET/PUT | `/api/admin/football-sync` | Qué descarga la sincronización automática de las ligas (jornada en curso o temporada) |
| POST | `/api/admin/football-sync/run` | Sincronizar ya la jornada en curso, unas fechas o la temporada, de todas o algunas ligas |
| POST | `/api/admin/sheet-downloads/cancel` | Vaciar la cola de actas pendientes (o, con `onlyFinished=true`, solo quitar de la lista las terminadas) |
| PUT | `/api/admin/seasons/{seasonYearId}/current` | Cambiar la temporada actual |
| GET / POST / PUT / DELETE | `/api/admin/injury-types[/{code}]`, `/api/admin/body-sites[/{code}]` | Catálogos de tipos de lesión y de sitios del cuerpo; lo que ya usa alguna lesión no se borra (409), se retira (`active = false`) |
| GET / POST | `/api/admin/club-invitations[/clubs, /{id}/revoke]` | Invitaciones de un solo uso para que un club se dé de alta en la beta cerrada (`Registration:ClubInviteRequired`): buscar el club, crearla y anularla |
| GET / POST | `/api/admin/clubs`, `/api/admin/clubs/{id}/verification-email` | Clubes con cuenta y desde cuándo están verificados; a uno sin verificar, le vuelve a mandar el correo para que lo acepte (con el límite de la cuenta: 409 `auth.verification_too_soon`, `auth.already_verified`). El administrador no verifica a mano |
| GET / PUT / POST | `/api/admin/licenses`, `/api/admin/licensing-settings`, `/api/admin/licenses/{licenseId}/simulate` | Licencias y cobros de todos los clubes con su resumen; precios y prueba de las licencias; simular un aviso de la pasarela (solo con la simulada) |
| GET / POST | `/api/admin/payment-events`, `/api/admin/payment-events/{id}/retry` | Cola de avisos de la pasarela (pendiente, procesado, ignorado o fallido) y reintentar uno |
| GET | `/api/admin/pass-history`, `/api/admin/pass-transactions`, `/api/admin/pass-earnings` | Histórico de pases, libro de movimientos del dinero de los pases (ventas, cobros y devoluciones con el saldo de cada club) y ventas por club |
| GET / PUT / POST / DELETE | `/api/admin/moderation/referee-comments[/{ratingId}/hidden]`, `/api/admin/moderation/forbidden-words[/{term}]`, `/api/admin/moderation/check` | Comentarios de las notas a los árbitros (retirar uno o volver a publicarlo) y lista de palabras prohibidas |
| GET / POST / PUT / DELETE | `/api/admin/analytics`, `/api/admin/cookies[/{id}]`, `/api/admin/cookies/policy` | Uso de la web, catálogo de cookies con sus nombres y publicar una versión nueva de la política |

Lo interno de una plantilla (`GET /api/squads/{id}`, sus partidos, actas, convocatorias, lesiones y estadísticas) lo
ven su cuerpo técnico vigente, sus jugadores vinculados y el club que gestiona el equipo (`SquadAccess`; 403
`squad.private` en otro caso). Que la plantilla sea pública no lo enseña a nadie: solo deja que otras cuentas pidan un
pase para el acta interna o el vídeo de un partido. Escribir es solo del cuerpo técnico vigente
(`Resolvers.SquadForStaffAsync`): el club consulta y recibe 403 `squad.club_read_only`, y un nombramiento caducado o
revocado deja de poder editar y de ver. Las rutas con `RequireLicense` (`Hosting/LicenseEndpointFilter.cs`) piden
además que el equipo tenga la licencia vigente (403 `license.required`); quien tiene un pase del vídeo no necesita
licencia propia. La comparativa "frente a la liga" de un jugador suma las actas de su plantilla y las de las
plantillas públicas de la liga.

Los endpoints no conocen los handlers: reciben la fachada de la capa Repository por inyección y la
llaman en una línea, p. ej. `(Guid squadId, ISquadsRepository squads, CancellationToken ct) => squads.GetStatsAsync(squadId, ct)`.
Los handlers se registran por reflexión (`AddApplication`), las fachadas en `AddRepositoryLayer()`, y
los commands pasan por un decorador que ejecuta sus validadores. Las excepciones de dominio/aplicación se
traducen a `ProblemDetails` (400 validación o cuerpo malformado, 401, 403, 404, 409, 422 regla de negocio).

## Licencias, pases y cobros

### Licencias

- `AccountLicense` (`Domain/Licensing`) es de un **club** (cubre sus equipos vinculados, con su cuerpo técnico y sus
  jugadores) o de una **persona**, jugador o entrenador: la **individual**, para sus herramientas propias cuando no le
  cubre la de un club; nunca abre lo privado de ningún equipo. Se cobra por partidas (`LicenseItem`): la de club, cada
  licencia de técnico (`StaffSeat`, una bolsa del club que reparte entre sus equipos) y las individuales.
- Empieza con una prueba, una sola vez por cuenta (la del club cuenta desde que vinculó su primer equipo); después es
  una suscripción mensual o anual que se renueva sola hasta cancelarla, con 3 días de cortesía mientras se cobra la
  renovación (`RenewalGraceDays`). Sin licencia vigente se pierde el acceso a lo privado (que se conserva), no a lo
  público: lo comprueban `RequireLicense(LicenseScope.Squad | Video | Player | Team)` en las rutas e `ILicenseGate`.
- Moneda, días de prueba (30), técnicos de la prueba (2), tope de técnicos por club (30), días de los avisos de
  caducidad (15 y 5), el espacio de vídeo (50 GB incluidos, ampliaciones de 50 GB, tope de 40) y los precios mensual y
  anual con IVA de cada partida son valores de partida de la tabla `LicensingSettings` (con `LicensePrices`), que cambia
  el administrador; valen para las altas y renovaciones nuevas.
- **Espacio de vídeo** (desde el 02-12-2026): la licencia de club incluye `IncludedStorageGb` para los vídeos de todos
  sus equipos, también en la prueba, y se amplía por bloques de `StoragePackGb` (`LicenseItem.StoragePack`, precio
  provisional 1,50 €/mes o 15 €/año). Las ampliaciones van como los técnicos: solo con la licencia contratada y
  renovándose (`AccountLicense.ChangeStoragePacks`, `PUT /api/licensing/club/storage-packs`); añadir vale ya y cobra la
  parte proporcional (`StoragePacksProrationCents`, pago `LicensePaymentKind.StoragePacks`); quitar deja
  `NextStoragePacks` para la renovación, pero el espacio baja ya (`StoragePacksInEffect`, como `StaffLimit`) y nunca por
  debajo de lo que ocupan los vídeos (`license.storage_too_small`). Al volver a contratar con el periodo aún pagado, las
  ampliaciones pasan a la suscripción nueva (`StoragePacksToCarry`). GB de 10⁹ bytes, como factura R2
  (`StorageUnits`). En Stripe, la suscripción lleva una línea más (`storage_pack`) y cada cambio a mitad de periodo deja
  en sus metadatos `last_change` (`staff_seats` o `storage_packs`), que viaja en la factura y dice a qué apuntar el
  cobro (sin el metadato, técnicos). Lo que ocupa se cuenta en la base (`ClubVideoSpace`): los vídeos sin borrar de
  todos los equipos del club, de todas las temporadas, más lo declarado por las subidas abiertas sin caducar; ver
  *Vídeos de partido*.
- **Aviso de poco espacio** (desde el 03-12-2026): `VideoStorageAlerts` deja en la campanita del club un aviso
  `VideoStorageLow` (enlace a `/club/espacio`) cuando sus vídeos pasan del 80 % («Queda poco espacio de vídeo») y del 95 %
  («casi lleno») del espacio, con lo que ocupan, el total y lo libre; uno solo abierto (clave `video-storage:{nivel}:{GB}`),
  que se resuelve al bajar de ese nivel (vídeos borrados) o al cambiar el espacio (otra clave), y el mismo no vuelve en una
  semana. Un vídeo que no cabe (`ClubVideoSpaceGuard`) avisa también, una vez al día y por espacio
  (`video-storage:full:{GB}:{día}`). Se revisa al empezar una subida, al subir, al borrar un vídeo, al cambiar las
  ampliaciones y cada 6 horas (trabajo `license-alerts`).
- Pasarela: `Licensing:Provider`. Con `mock` (`MockPaymentGateway`: Development, FakeDatos y Pilot) se hace de Stripe
  sin cobrar: las sesiones de pago (`MockCheckoutSessions`) se completan en la página de
  pago con las tarjetas de prueba de Stripe, la pasarela deja en la cola los mismos avisos que mandaría Stripe y el
  trabajo `license-renewals` cobra (sin cobro real) las renovaciones. Con `stripe` (`StripeLicensePaymentGateway`) se
  paga en Stripe Checkout y los avisos llegan por `POST /api/licensing/stripe/webhook`. Los pagos quedan en
  `LicensePayments`. Production usa `stripe` (desde el 05-12-2026) y la API no arranca (`LicensingOptionsValidator`,
  con `LicensingOptions.Problem`) si falta la clave secreta (`sk_live_`/`rk_live_`: en Production nunca la de pruebas)
  o el secreto del webhook (`whsec_`), ni con `mock`: con la simulada cualquiera contrataría sin pagar. En el resto de
  entornos solo comprueba que el proveedor esté bien escrito (`Stripe` con mayúscula ya no cae en la simulada) y, con
  `stripe`, las claves y las URL de vuelta.
- Los avisos de la pasarela van a una cola (`PaymentEvents`) y `PaymentEventWorker` los aplica en orden de llegada;
  si uno falla se reintenta a 1, 5 y 15 minutos, 1 y 6 horas y después queda fallido, para reintentarlo desde `/jobs`.

### Pases

- `MatchPass` abre a una cuenta lo interno que una plantilla tiene de un partido ya jugado: el acta interna entera
  con los datos del equipo pero sin las notas del cuerpo técnico, los vídeos o las dos cosas y, si se permite, la
  descarga. Lo genera el club o el primer entrenador vigente (el resto del cuerpo técnico ve los pases del partido,
  con `canGive` a false, pero no los da ni los revoca): un código de 12 caracteres (enlace `{frontal}/pase/{código}`)
  de un solo canje que caduca si no se canjea en `Passes:RedeemDays` días (30); canjeado, queda ligado a esa cuenta
  para siempre. Solo se revoca mientras nadie lo ha canjeado: uno canjeado, de pago o gratis, ya no
  (`pass.redeemed_cannot_revoke`, 422; migración `RedeemedPassNotRevocable`), y los de antes de esa regla que se
  revocaron después de canjearse siguen revocados.
- **Solicitudes** (`MatchPassRequest`): sobre una plantilla pública, una cuenta de fuera pide el acceso a un partido
  jugado; al club le llega un aviso y, si la aprueba, se genera el pase que solo puede canjear quien lo pidió. Una
  plantilla privada no acepta solicitudes (`pass_request.squad_private`).
- **Mandar a una cuenta**: al generar el pase, `sendTo` (`kind` = `Club`, `Coach` o `Player` y el `id` de su perfil, no
  el de su cuenta de acceso) lo liga a esa cuenta (`ForUserId`, con el nombre en `ForUserName`): solo ella puede
  canjearlo (`pass.not_for_you`), le espera en «Por canjear» y le llega un aviso a la campanita (`PassReceived`, que se
  resuelve al canjearlo o al revocarlo). `GET /api/squads/{id}/pass-recipients?q=` dice a quién, sin enseñar a nadie
  nada que hoy no vea: los clubes y los técnicos con perfil (los que encuentra cualquiera en el buscador), los jugadores
  con cuenta de las plantillas que lleva quien lo manda (sin los que causaron baja) y quien ya trató con él (pidió
  acceso al club, o canjeó o recibió uno de sus pases); nunca la propia cuenta ni quien ya ve lo interno de esa
  plantilla. Al generar se comprueba con la misma lista (409 `pass.recipient_inside` o `pass.recipient_not_allowed`).
  Migración `PassSentToAccount` (rellena el nombre de los pases de solicitudes que ya había).
- **Mis pases**: `GET /api/passes/mine` da los canjeados (`passes`), los que la cuenta tiene por canjear (`toRedeem`:
  los pases de sus solicitudes aprobadas y los que le han mandado, sin canjear, primero los que aún valen; los caducados
  y revocados, para saber qué pasó; `fromRequest` y `sentByCoach` dicen de dónde viene) y sus solicitudes.
  `GET /api/passes/given` da los pases que ha dado quien pregunta (hasta 500, del más reciente): el técnico, los que
  generó él (`CreatedByCoachId`); el club, todos los de sus equipos, con quién dio cada uno y, si va ligado a una
  cuenta, cuál (`forAccount`); `canRevoke` solo si nadie lo ha canjeado y aún puede dar pases de esa plantilla, y `canGive` si ahora puede dar pases. `GET /api/passes/giveable` da
  las plantillas de las que puede dar pases (el club, las de sus equipos; el técnico, aquellas de las que hoy es el primer entrenador) con sus
  partidos ya jugados y si tienen acta interna y vídeo. Generar sigue siendo `POST /api/squads/{id}/matches/{matchId}/passes`,
  con las mismas comprobaciones que desde el acta interna.
- **Precios** (`MatchPassPrice`): el club fija uno por defecto para el acta y otro para el vídeo y, si quiere, uno
  propio por partido. Solo cobra pases el club con la cuenta de cobro activa (`PassSelling`): sin ella, sus pases solo
  pueden ser gratis (409 `pass.price_needs_payout_account` y parecidos).
- **Venta** (`PassSale`): un pase con precio se cobra al canjearlo con `IPaymentGateway`, que de momento es
  `FakePaymentGateway` (simulado, sin cobro real), y se guarda el reparto: `Passes:ClubSharePercent` (60) para el
  club y el resto para la plataforma; el porcentaje queda en cada venta y cambiarlo no reescribe el pasado.
- **Sin pagos simulados en publicación** (`Passes:SimulatedPayments`, false solo en Production hasta conectar Stripe
  Connect): con la pasarela simulada no se abre ninguna cuenta de cobro (409 `payout.unavailable`), así que ningún club
  puede poner precio y sus pases solo son gratis; si quedara alguna cuenta activa de antes, `FakePaymentGateway`
  rechaza el cobro y `SimulatedPayoutProvider` el envío (el importe vuelve al saldo). Con una pasarela de verdad
  (`IClubPayoutProvider.Simulated` = false) el ajuste no cuenta.

### Saldo y cobros del club

- `ClubPayoutAccount`: la cuenta de cobro del club en la pasarela. El CIF, la cuenta bancaria y la verificación los
  guarda la pasarela; la app, solo su referencia, su estado y los últimos dígitos.
- `PassTransaction`: el libro de movimientos del dinero de los pases (cada venta, cada cobro y cada cobro devuelto).
  Solo se añaden filas, con los nombres de entonces; el saldo de un club es la suma de su columna `ClubCents`.
- `ClubPayout`: «Cobrar» manda todo el saldo a la cuenta bancaria del club, desde `Passes:MinPayoutCents` (20 €). Se
  apunta antes de pedírselo a la pasarela y, si la pasarela lo rechaza o el banco lo devuelve, el importe vuelve al
  saldo. El trabajo `pass-payouts` (cada 5 minutos) da por recibidos los que ya han llegado, devuelve los rechazados,
  reintenta los que se quedaron sin pedir y manda solo el saldo que lleva `Passes:AutoPayoutDays` días (80) sin cobrar.
- La pasarela de cobros es `SimulatedPayoutProvider`: hace de Stripe Connect sin mover dinero (el alta de la cuenta
  sale bien al momento con una cuenta bancaria de prueba y cada cobro «llega» a los `Passes:SimulatedPayoutMinutes`).

### Taquilla

Solo de los partidos **en casa** de los equipos del club (fuera no se cobra entrada: 409 `attendance.away_match`), solo
de la cuenta de club y con su licencia vigente (403 `attendance.license_required`; lo apuntado se conserva).

- **Modelo**: `MatchAttendance` (`MatchAttendances`) con `FreeEntries` (personas sin entrada), `OpenedAt`, `ClosedAt`,
  `CorrectedAt`, `DoorToken` y notas; sus tipos de entrada en `MatchTicketSales` (nombre, precio y `Sold`, lo apuntado a
  mano), y cada toque de la puerta en `MatchAttendanceEntries` (`Id` que pone el móvil, `TicketId` o nada si es sin
  entrada, `DeviceId`, `MadeAt` del móvil, `RecordedAt` y `UndoneAt` si se deshizo). Las cifras son lo de a mano más los
  toques sin deshacer; un partido está apuntado si se abrió en directo o se apuntó a mano (`CorrectedAt`).
- **En directo**: se abre el día del partido (hora de España) y nunca uno aplazado o cancelado (409
  `attendance.not_match_day`); la cuenta del club la abre con sus tipos de entrada (`/open`, o los cambia con
  `/tickets`; uno con toques no se quita: 422 `attendance.ticket_in_use`) y la vuelve a abrir si se cerró. Cada toque
  (`/entries`, hasta 500 por lote, en orden) es `Enter` (una persona) o `Undo` (el toque con ese id): un id que ya está
  no cuenta otra vez, así que los reintentos y la cola de un móvil sin cobertura no duplican nada; lo que no se puede
  guardar vuelve en `rejected` con su código y el resto se guarda. Con la taquilla cerrada todavía entra un toque hecho
  antes del cierre (o hasta 2 minutos después) si nadie la ha corregido a mano desde entonces; la hora de un móvil
  adelantado se recorta a la del servidor. La huella (`/stamp`) cambia con cada toque, «Deshacer» o cambio de la taquilla.
- **Enlace de la puerta**: `POST …/door-link` saca un código de 24 caracteres (único; uno nuevo deja sin valor el
  anterior) y `DELETE` lo quita. Con `/api/box-office/{token}`, sin cuenta, solo se ve y se lleva esa taquilla: abrirla
  si nadie la ha abierto, apuntar y cerrarla; vale hasta el final del día siguiente al del partido (404 después). Cambiar
  los tipos, volver a abrirla, corregirla y el enlace son solo de la cuenta del club.
- **A mano** (`PUT /api/clubs/me/attendance/matches/{matchId}`): desde el día del partido y con la taquilla cerrada
  (409 `attendance.box_office_open`). Guarda las cifras como vienen (con los toques ya dentro: se suman a `Sold` y
  `FreeEntries` y se borran) y, con `stamp`, comprueba que no ha entrado nada entretanto (409 `attendance.changed`).
- **Exportar** (`GET /api/clubs/me/attendance/export`): CSV para Excel (punto y coma, coma decimal, UTF-8 con BOM),
  una fila por tipo de entrada, con las personas sin entrada, y una de totales; solo los partidos en casa con taquilla
  apuntada. Sin `matchId`, toda la temporada (o la del equipo `teamId`); con `matchId` repetido (hasta 200), solo esos.
  El nombre lo pone la API: «Taquilla Local - Visitante dd-mm-aaaa» con uno (uno propio sin rival, por su nombre),
  «Taquilla del club 2026-2027 (3 partidos)» con varios y «Taquilla del club 2026-2027» con toda la temporada.
- La migración `AttendanceBoxOffice` pasó las filas de antes a «sin entrada» = asistentes − vendidas y las dejó como
  apuntadas.
- **Partidos propios** (desde el 03-12-2026, migración `OwnMatches`): los que no trae la liga (un amistoso, uno de copa,
  un torneo...) se añaden desde la taquilla en `OwnMatches` (`OwnMatch`: equipo del club, `Kind` = `Friendly`, `Cup`,
  `Tournament` u `Other`, rival y nombre escritos a mano, al menos uno de los dos —422 `own_match.name_required`—, fecha
  entre hace un año y dentro de un año —422 `own_match.date_out_of_range`— y campo si no es el de siempre). Son datos del
  entorno, nunca de la base real (la copia de los reales borraría un partido que no está allí), y no cuentan en la
  clasificación, las estadísticas, las sanciones ni las convocatorias. Su taquilla es la misma `MatchAttendance`, con
  `OwnMatchId` en vez de `MatchId` (siempre uno de los dos: `CK_MatchAttendances_OneMatch`), así que el directo, el enlace
  de la puerta, lo apuntado a mano y el CSV (columna «Jornada o tipo»: «Torneo · Torneo de Navidad») van igual.
  `HomeFixtures` busca el partido en los dos sitios; en las respuestas, `match` lleva el rival (o el nombre) como
  visitante, sin jornada, y `own` sus datos. Se listan los de la temporada que se está viendo y, si es la que está en
  curso, también los de después (la pretemporada). Cambiar el equipo se lleva la taquilla; con ella abierta no se cambia
  ni se borra (409 `own_match.box_office_open`), y borrarlo borra antes su taquilla (la FK no va en cascada: el club ya
  borra en cascada las dos tablas).

### Agenda del club

`GetClubAgendaHandler` junta la agenda de la plantilla de cada equipo del club en la temporada que se está viendo (la
misma consulta que `GET /api/squads/{id}/agenda`, una vez por plantilla, así el club ve lo mismo que el cuerpo técnico
de cada una) y marca cada evento con su equipo y su plantilla. Un partido entre dos equipos del club sale una vez por equipo.
Los equipos sin plantilla abierta salen en `teams` con `squadId` nulo. Solo la cuenta de club y con su licencia vigente
(403 `club_agenda.license_required`). No incluye la Agenda propia de cada entrenador (sus herramientas personales).

## Cambios de horario

Un partido que aún no ha empezado (o aplazado) puede pedir otra fecha y hora: `MatchReschedule` (Domain/Reschedules)
guarda la solicitud con su conversación (`RescheduleEntry`: propuestas con su fecha, mensajes, decisiones y lo que pasa
solo), y un partido tiene como mucho una abierta (en negociación o con acuerdo sin aplicar; índice único filtrado
`IX_MatchReschedules_MatchId_Open`, 409 `reschedule.already_open` si dos la abren a la vez). Hablan en nombre de su equipo
la cuenta del club que lo gestiona y los técnicos vigentes de su plantilla, con la licencia del club vigente
(`RescheduleAccess`; nunca los jugadores, y el administrador solo lee); para abrirla, el otro equipo tiene que tener
también club con licencia en la app (`reschedule.other_team_unavailable`).

- **Negociación**: la última propuesta es la que vale y la tiene que aceptar el otro equipo (`reschedule.own_proposal`;
  si ha llegado otra mientras la miraba, 409 `reschedule.proposal_changed`). El que la pidió la retira y el otro la
  rechaza (`end`). Cada línea avisa con un `Alert` `MatchReschedule` (que sale también como notificación push,
  categoría «Cambios de horario»): las propuestas y los mensajes, al otro equipo; lo demás, a los dos menos a quien lo
  hizo; cada aviso nuevo resuelve el anterior de esa solicitud. Los mensajes se moderan como los comentarios.
- **Acuerdo**: al aceptar, si el ámbito de la liga tiene correo (`FederationContact`, uno por `Territory`, desde la
  administración) y hay envío de correo, se encola después de guardar el acuerdo para la federación
  (`RescheduleEmails.Agreement`: el partido, la fecha que tenía, la acordada y quién la propuso y la aceptó, con
  `Reply-To` a los correos de las cuentas de los dos clubes) y una copia para cada club; nunca los mensajes. Sin correo,
  `send` lo manda después (409 `reschedule.federation_unavailable` si sigue sin poder) o un club apunta que lo ha
  presentado a mano (`presented`; el frontal saca el PDF). Hasta que la federación lo aplique, cualquiera de los dos lo
  puede anular.
- **La fecha del partido no se toca**: manda el calendario de la liga. `MatchReschedule.Refresh` pasa la solicitud a
  `Applied` cuando el partido tiene la hora acordada (±1 min) y a `Expired` si empieza, se juega o se cancela, si llega
  la hora que tenía sin acuerdo o si pasan 3 horas de la acordada sin publicarse. Lo hacen el trabajo
  `match-reschedules` (cada 30 min, y también cuando `real-data` trae partidos cambiados) y cada acción antes de
  aplicarse; al leer, `StatusFor` lo calcula sin guardar (las consultas no escriben).
- Concurrencia: `MatchReschedules` lleva `rowversion` (dos personas contestando a la vez: la segunda recibe 409 y
  recarga).

## Ligas, grupos y proveedor de datos

Cada **competición** es una liga concreta (categoría + grupo) con su nivel y su propia temporada activa:

| Nivel | Competiciones (temporada 2026/27) |
|---|---|
| `National` | 1ª RFEF, 2ª RFEF, 3ª RFEF |
| `Regional` | 1ª AsturFútbol, 2ª AsturFútbol · Grupos 1-2, 3ª AsturFútbol · Grupos 1-4 |
| `Professional` | Primera y Segunda División (desactivadas por defecto) |
| `Cup` / `Youth` | Copa AsturFútbol, División de Honor juvenil (desactivadas por defecto) |

Cada liga tiene además su **ámbito** (`Territory`, `Competitions.TerritoryId`): Nacional (profesionales, RFEF y sus
copas) o el de su comunidad. Nacional y Asturias vienen de serie y una comunidad nueva se crea sola la primera vez que
se sincroniza una liga suya. Se elige ámbito → liga/grupo → equipo (`GET /api/competitions`,
`GET /api/teams?competitionId=`). La plantilla de un equipo no se crea a mano: nace, con las fichas publicadas, cuando
un técnico canjea su nombramiento o cuando el club la abre (`POST /api/clubs/me/teams/{teamId}/squad`). La comparativa
"frente a la liga" se hace siempre contra la competición del equipo.

`IFootballDataProvider` devuelve instantáneas (ligas con su temporada, equipos, partidos, clasificación y
plantillas); `SyncSeasonCommand` las vuelca al dominio de forma idempotente, liga a liga (un fallo en una
no impide sincronizar las demás). Se elige en `appsettings.json` → `FootballData:Provider`:

- **`futbolasturiano`** (por defecto): lee la API REST pública de [futbolasturiano.es](https://www.futbolasturiano.es)
  (WordPress + SportsPress; su `robots.txt` permite el acceso y se respeta un ritmo de una petición cada 150 ms
  identificándose con un User-Agent propio). Mapeo:
  - ligas y grupos → taxonomía `sp_league` (clasificadas por nombre con `LeagueClassifier`); temporada → `sp_season`
    (`FootballData:FutbolAsturiano:Season`, vacío = la más reciente);
  - equipos → `sp_team` por liga/temporada, con escudo embebido, más los que aparezcan en el calendario sin etiquetar;
  - partidos → `sp_event` (jornada `day`, goles en `results`; sin resultado = programado). La fecha real es `date`
    (hora peninsular, `FootballData:FutbolAsturiano:TimeZone`); `date_gmt` se queda a menudo con la fecha provisional
    del calendario (domingo a las 12:00) y no se usa;
  - **partidos ocultos por la API**: WordPress marca como "programados" (`future`) los partidos cuya fecha de
    publicación aún no ha llegado, y la API pública no los devuelve aunque la web los muestra. Afecta a la jornada en
    curso (se publica el domingo a las 12:00) y, en algunas ligas como 3ª AsturFútbol, a casi todo el calendario
    futuro. La cabecera `X-WP-Total` sí los cuenta, y cada liga ocupa un bloque de ids consecutivos, así que los
    huecos del bloque son exactamente esos partidos: se leen de su página pública (`/?p={id}`, con AngleSharp) para
    sacar jornada, fecha y hora, equipos, resultado y campo (`HiddenEventPlanner`, `EventPageParser`). Cada página
    tarda segundos, así que los ya guardados se reutilizan, solo se releen los que se juegan en los próximos
    `HiddenEventRefreshDays` días (hora definitiva, resultado) y las lecturas nuevas tienen un tope por liga
    (`HiddenEventPagesPerLeague`); el resto llega en las siguientes sincronizaciones, empezando por las jornadas
    más próximas. `RecoverHiddenEvents = false` lo desactiva;
  - clasificación → `sportspress/v2/sp_table` (`data` por id de equipo);
  - plantillas → catálogo completo de `sp_player` agrupado por `current_teams` (una descarga por sincronización).
    La web publica plantillas en 1ª/2ª/3ª RFEF y 1ª AsturFútbol; en 2ª y 3ª AsturFútbol no, por lo que ahí la
    plantilla nace vacía y el cuerpo técnico añade las fichas a mano.
  - Qué se sincroniza: `IncludeNational`, `IncludeRegional`, `IncludeProfessional`, `IncludeCups`, `IncludeYouth`
    y, para afinar, `IncludeLeagueIds` / `ExcludeLeagueIds` (ids de `sp_league`).
  - Una sincronización completa (10 ligas) son ~110 peticiones a la API más las páginas de partidos ocultos: la
    primera, con la base de datos vacía, tarda varios minutos; las siguientes, uno o dos.
  - A veces la web lleva a otra página (publicidad, una noticia u otro partido) con un 200 en vez de lo pedido: los
    datos tienen que quedarse en `/wp-json/` y empezar como JSON, y cada página tiene que ser la de su entrada. Si no lo
    son, se vuelve a pedir como cualquier fallo de la web (3 intentos, con 2 y 4 segundos de espera) y de la otra
    página no se lee nada; si sigue igual, la pasada falla diciendo adónde la mandó.
- `fake`: tres ligas ficticias generadas en memoria (sin red), con plantillas solo en dos de ellas.
- `jsonfiles`: lee `competitions.json`, `competitions/{id}/{teams,matches,standings}.json` y
  `rosters/{teamId}.json` de `FootballData:JsonFiles:Directory`. Ideal para enchufar un scraper externo.

El worker `FootballDataSyncWorker` sincroniza cada `SyncIntervalMinutes` minutos (60 por defecto) contados desde la
última ejecución guardada en `JobRuns`: arrancar la API **no** vuelve a sincronizar si no ha pasado ese tiempo.

Qué descarga cada pasada está en la tabla `FootballSyncSettings` (editable en `/jobs`, `GET/PUT /api/admin/football-sync`):

- **Jornada en curso** (por defecto): los partidos de hoy menos `DaysBack` a hoy más `DaysAhead` (3 y 4: de miércoles a
  miércoles), pidiendo a `sp_event` solo esas fechas (`after`/`before`), más las clasificaciones. Los equipos solo se
  piden si aparece uno nuevo y las plantillas solo si `RostersInRound`. De los partidos ocultos solo se releen los ya
  guardados de esas fechas que han empezado o empiezan en 6 horas y aún no tienen resultado.
- **Temporada completa**: lo de siempre (calendario entero, búsqueda de partidos ocultos nuevos, equipos y
  plantillas). La pasada automática lo es cada `FullSyncEveryDays` días (7; 0 = solo a mano) o siempre, si así se fija.
- A mano (`POST /api/admin/football-sync/run`): jornada en curso, unas fechas (hasta 366 días) o temporada completa,
  de todas las ligas o de las elegidas, con o sin plantillas. Cada ejecución guarda su alcance en `JobRuns`.

## Temporadas

La temporada de la app (`SeasonYears`, p. ej. 2026/2027) es el dato padre: cada liga tiene su temporada (`Seasons.SeasonYearId`)
y de ella cuelgan partidos, clasificaciones, plantillas y actas. `GET /api/seasons` las lista con la actual marcada y la
elegida viaja en la cabecera `X-Season` (id o nombre, `2025-2026`); sin ella, la actual. Las pasadas solo se consultan
(`season.closed` al editar). La sincronización crea
la temporada nueva y la hace actual; el administrador puede cambiarla con `PUT /api/admin/seasons/{id}/current`.

## Cookies y analítica propia

- `CookieDefinitions`: lo que la web guarda en el navegador (necesarias y de preferencias, exentas; analítica, con
  consentimiento), editable desde `/jobs` → Cookies. `CookiePolicies`: versión vigente; publicar otra vuelve a preguntar.
- `CookieConsents`: cada elección (visitante anónimo, cuenta si la había, qué aceptó y con qué versión). Sin IP ni navegador.
- `AnalyticsEvents`: páginas vistas, búsquedas y clics, solo de quien aceptó la analítica con la versión vigente (el
  servidor lo comprueba con el id de consentimiento; el de analítica, `tt.aid`, es otro y se borra al retirarlo). Guardan
  quién actúa (anónimo, jugador, técnico, club y su club) y de qué equipo, liga, partido o plantilla es la página. Se
  borran a los 13 meses. Informe en `/jobs` → Uso de la web (`GET /api/admin/analytics`), por club como actor o como página.
- En `CookieDefinitions` están también el service worker de la web (necesario) y la suscripción a las notificaciones
  push (de preferencias, solo si se activan), con los tipos de almacenamiento `ServiceWorker` y `PushSubscription`: ver
  *Notificaciones push*.

## Trabajos en segundo plano y página /jobs

Todo lo que se hace solo son trabajos (`Infrastructure/Jobs/JobScheduler.cs`):

| Trabajo | Cada | Qué hace |
|---|---|---|
| `football-data` | `FootballData:SyncIntervalMinutes` (60 min) | Datos de las ligas (ver *Ligas, grupos y proveedor de datos*) |
| `official-sheets` | `OfficialSheets:BackgroundScanMinutes` (60 min) | Actas públicas que faltan o toca refrescar, hasta `BackgroundBatch` (60) por pasada |
| `weekly-sheets` | Semanal (`WeeklyQueueDay` y `WeeklyQueueAt`: lunes a las 07:00, hora de la federación) | Pone en cola las actas de los últimos `WeeklyQueueDays` (7) días de las ligas de la federación asturiana |
| `match-officials` | Como `football-data`, nunca menos de 60 min | Equipo arbitral y cuerpo técnico de cada partido con sus tarjetas: de las actas ya descargadas y, si falta, de la página del partido en futbolasturiano.es (hasta 60 por pasada) |
| `league-zones` | 1 día | Puestos de ascenso, promoción y descenso de cada liga (los colores de la clasificación de futbolasturiano.es) |
| `grounds` | 1 día | Campos nuevos al catálogo y su dirección en OpenStreetMap (una petición por segundo) |
| `committee-sanctions` | 3 horas | Sanciones del comité de competición en asturfutbol.es: una petición por grupo, solo si tiene una jornada jugada sin publicar (o una vez por semana) |
| `match-reports` | 1 hora | Crónicas de futbolasturiano.es de los partidos con el acta cerrada, para encontrar lesionados; solo se guardan esas frases |
| `suspension-alerts`, `injury-proposals`, `callup-reminders`, `injury-carry-over` | 1 hora | Avisos de sanciones, posibles lesiones, convocatoria sin enviar el día antes y lesiones abiertas a la temporada nueva; solo leen la base del entorno |
| `match-reschedules` | 30 min | Pone al día los cambios de horario abiertos con el calendario de la liga (aplicados o sin aplicar; ver *Cambios de horario*) |
| `license-alerts` | 6 horas | Aviso al club cuando su licencia va a acabar sin renovarse y cuando sus vídeos pasan del 80 % o del 95 % del espacio |
| `license-renewals` | 1 día | Solo con la pasarela simulada: cobra (sin cobro real) las renovaciones que tocan |
| `pass-payouts` | 5 min | Cobros de los clubes (ver *Licencias, pases y cobros*) |
| `real-data` | `RealData:CopyMinutes` (5 min) | Trae a la base del entorno lo nuevo de la base de datos reales |
| `video-transcode`, `video-analysis` | Externos | La compresión la ejecuta el servicio de vídeo y el análisis el trabajador de análisis desde el equipo con la GPU (el servicio abre y cierra su ejecución): una por vídeo comprimido o analizado; aquí solo se enseña su historial (sin horario ni lanzamiento a mano) |

Los que descargan de webs (`football-data`, `official-sheets`, `weekly-sheets`, `match-officials`, `league-zones`,
`grounds`, `committee-sanctions` y `match-reports`) escriben en la base de datos reales y solo los ejecuta el entorno
que tiene su bloqueo (ver *Datos reales compartidos*); su historial vive en esa base. Cada ejecución queda en la tabla
`JobRuns` (automática o a mano, estado, resumen, errores y llamadas hechas) y cada llamada real a una web externa en
`ScrapeRequests` (proveedor, URL, código, duración y ejecución). Al arrancar se lee la última ejecución de cada trabajo
y se espera a que pase su intervalo; las que quedaron a medias se marcan como interrumpidas. Se guardan 30 días de
llamadas y 180 de ejecuciones. Los errores de una ejecución se marcan como vistos o solucionados (dejan de salir en
ámbar) y una ejecución terminada se puede borrar del historial.

La página oculta `/jobs` del frontal (sin enlace en el menú) muestra todo eso y permite lanzar cada trabajo a mano.
Lanzar un trabajo abre «Descargas en directo» (`GET /api/admin/live-downloads`) en su apartado: ahí están todos los
trabajos con su paso en curso y lo último que han tocado (`IJobProgress`, en memoria; el planificador abre y cierra cada
ejecución y cada trabajo cuenta sus pasos). Si la federación está en pausa, las actas lanzadas a mano quedan pedidas
para cuando acabe (no se la saltan) y la tarjeta enseña hasta cuándo y por qué. Las esperas largas de los trabajos van
a trozos de un minuto mirando el reloj real (`WallClockDelay`): con el equipo suspendido el temporizador de .NET no
avanza y una pausa de 30 minutos podía alargarse toda la noche.
Solo entra el administrador: `POST /api/admin/login` con el usuario del rol `Admin`, que se crea al arrancar a partir
de `Admin:UserName` y `Admin:Password`. La contraseña va en user-secrets, nunca en appsettings:

```bash
dotnet user-secrets set "Admin:Password" "<contraseña>" --project src/Atilen.Api
```

Si se cambia el secreto, la contraseña guardada se sustituye en el siguiente arranque. Todo `/api/admin/*` exige ese
token (claim `admin`).

En el piloto y en publicación (`Admin:RequireMfa`; lo apagan `appsettings.Development.json` y
`appsettings.FakeDatos.json`) el login tiene un segundo paso con una app de autenticación TOTP (Microsoft
Authenticator): tras la contraseña, `POST /api/admin/login` no da el token sino un billete de 5 minutos, y el token
llega con `POST /api/admin/login/mfa` y el código de 6 cifras. La primera vez el login enseña además el QR (y la clave
para escribirla a mano); el primer código bueno deja la app dada de alta y el QR ya no vuelve a salir. Las contraseñas
y los códigos falsos cuentan para el bloqueo (5 fallos seguidos, 15 minutos; sin bloqueo en desarrollo ni en datos
falsos) y un código ya usado no vale.
Si se pierde el móvil, `Admin__ResetMfa=true` (`TT_ADMIN_RESET_MFA` en `.env.production`, o en `.env.pilot` en el
piloto) cambia la clave al arrancar y el siguiente login vuelve a enseñar el QR; después hay que volver a ponerlo en
`false`.
Con el segundo paso activo, `Admin:Password` puede no cumplir las reglas de contraseña de las cuentas: el
administrador se crea igual (con un aviso en el log), porque sin el código de la app no basta con la contraseña.

**Visor de solo lectura.** Con su token, el administrador ve todo lo que vería una cuenta y lo interno de cada plantilla
(plantillas privadas aunque el equipo no tenga licencia, actas internas, estadísticas, lesiones, sugerencias, previa,
fichas de jugador, vídeos y el buscador con todas las plantillas): `ICurrentUser.IsAdmin` cuenta en `SquadAccess.CanView`
e `IsInsiderAsync`, en `LicenseGate` (sin crear licencias de prueba al mirar) y en `VideoAccess` (nivel `Admin`). Nunca
es gestor (`IsManagerAsync` sigue en falso) y la política por defecto solo le deja GET/HEAD: cualquier escritura de las
rutas de las cuentas le da 403, y las rutas de la cuenta propia (`/me`, `/api/squads/mine`) no tienen nada que darle.
El frontal usa su sesión para leer cuando no hay una cuenta abierta y lo indica con una banda «Modo administrador».

## Acta pública: asturfutbol.es

Cada partido tiene un **acta pública** (alineaciones, cambios con minuto, goles y tarjetas), igual para todos, y
además el **acta interna** que lleva el cuerpo técnico de cada club (privada). El acta pública sale solo de la
federación (`OfficialSheets:Sources` = `asturfutbol`; `SyncOfficialSheetCommand`, fuentes en
`Application/OfficialSheets/PublicSheetSources.cs`). El acta guarda de qué web salió (`Provider`, `SourceUrl`). Antes
de acceder a la web se consulta SQL: las actas completas no se vuelven a descargar.

Si alguna vez se guardaron actas de una web que ya no está en `OfficialSheets:Sources`, siguen en la base pero
**ocultas**: el almacén solo devuelve las de las webs configuradas, y la descarga las sustituye por la de la federación
en los partidos de equipos con plantilla.

El proceso en segundo plano (`OfficialSheetSyncWorker`, trabajo `official-sheets`) atiende primero las actas que piden
los usuarios al abrir un partido, después las pedidas desde `/jobs` o puestas en cola por `weekly-sheets` (tabla
`SheetDownloads` de la base de datos reales, que sobrevive a los reinicios y por la que los demás entornos piden las
suyas) y, cada `BackgroundScanMinutes` desde la última pasada guardada, planifica en lotes de `BackgroundBatch` los
partidos jugados de equipos con plantilla en la app que siguen sin acta o toca refrescar. El frontal consulta nuestra
API y su botón «Consultar datos guardados» no fuerza el scraper.

Mientras futbolasturiano.es no publica el resultado, el partido lleva el del acta que ha cerrado el árbitro
(`SyncOfficialSheetCommand`), salvo si la liga lo da por aplazado o cancelado; la descarga de la liga lo sustituye por
el suyo en cuanto lo trae (puede ser de despacho) y nunca lo borra.

### asturfutbol.es

La web de la RFFPA ([asturfutbol.es](https://www.asturfutbol.es)) no tiene API: `AsturfutbolOfficialSheetProvider` lee
sus páginas (`Infrastructure/OfficialSheets/Asturfutbol`, AngleSharp). **De esta web solo se descargan las actas (con
el calendario y las jornadas para localizarlas) y la página de sanciones del comité de competición** (trabajo
`committee-sanctions`, `CommitteeSanctionsWorker`): ni fichas de equipo, ni campos, ni escudos, porque bloquea la IP si
se le pide deprisa. Particularidades:

- Las páginas son públicas pero exigen una cookie de sesión: la primera petición redirige a `/pnfg/NLogin`, que la fija
  y devuelve a la página pedida (`AsturfutbolClient` conserva las cookies y controla cada redirección). Sin cookie
  responde una página vacía ("No se ha aceptado el cookie"). Las páginas no declaran charset (ISO-8859-1).
- Todas las lecturas de la federación (calendario, jornadas, actas y sanciones) pasan por el mismo control.
  `FederationHttpCache` guarda páginas y respuestas 404 durante `CacheHours` (24) y los fallos durante
  `FailureRetryMinutes` (60); también reserva la URL para impedir descargas simultáneas entre procesos.
  `FederationRequestStates` guarda los contadores, la tanda en curso y la pausa global. Sobreviven a reinicios y se
  comparten entre instancias conectadas a la misma SQL.
- La web corta la sesión en la petición 14 de una tanda seguida e ir deprisa bloquea la IP unas horas. Valores de
  `appsettings.json` (`OfficialSheets:Asturfutbol`): una petición cada 20 s (`RequestDelayMs`), como mucho 24 por hora
  (`MaxRequestsPerHour`; los contadores usan horas UTC) y sin tope diario (`MaxRequestsPerDay = 0`), en tandas de 12
  (`MaxRequestsPerBurst`) con 30 minutos de descanso (`BurstRestMinutes`) y una sesión nueva en cada tanda. Cada
  redirección cuenta como una petición.
- Una página vacía (sesión perdida) se repite una vez con sesión nueva al cabo de 60 s (`RejectionRetries`,
  `RejectionRetrySeconds`); si sigue vacía, la web queda en pausa 30 minutos (`RetryPauseMinutes`), el doble con cada
  rechazo seguido, hasta 6 horas (`MaxRetryPauseHours`). Solo un 403/429 o una página de bloqueo explícita cuentan
  como bloqueo y pausan todo `BlockedPauseHours` (24); un 5xx o un `Retry-After` pausan al menos `FailureRetryMinutes`
  (60) y se respeta un `Retry-After` mayor. Fuera de eso no hay reintentos HTTP inmediatos. Estos límites son
  configurables, no un umbral garantizado por la federación. `OfficialSheets:Enabled=false` desactiva las descargas y
  permite seguir consultando los datos guardados.
- Los marcadores llevan dígitos ofuscados (clases `fa-N` y `<span>` ocultos con cifras señuelo): no se usan; los
  goles se cuentan por goleador y el resultado del partido es el de futbolasturiano.es (o, mientras no lo publica, el
  de esos goles del acta cerrada).
- Localización de un acta (`OfficialSheetLocator`): la competición se busca por nombre en los desplegables del
  calendario (`NFG_CmpJornada`, con alias para "Tercera Federación" = 3ª RFEF) y se guarda en `Season.OfficialRef`
  como `competición/grupo/temporada`; la jornada (`NFG_CmpJornada?...&CodJornada=`) lista los partidos con el botón
  del acta (`CodActa`), que se emparejan con los nuestros por parecido de nombres de equipo (`TeamNameSimilarity`:
  palabras significativas y letra del filial) y quedan guardados en `Match.OfficialRef` (y los códigos de equipo en
  `Team.OfficialRef`) para no volver a buscarlos.
- **Árbitro designado** (`MatchOfficialsSync`, último paso del trabajo «Árbitros y cuerpos técnicos»): la misma página de
  la jornada trae bajo cada partido `Árbitro: APELLIDOS, NOMBRE` en cuanto la federación lo designa. Para los partidos de
  los próximos 6 días de las ligas que publica la federación se relee la jornada (como mucho una vez cada 6 horas:
  `FederationHttpCache.FetchedAt`, dentro de los mismos límites) y se guarda en `RefereeDesignations` (base de datos
  reales, copiada a cada entorno), aparte de `MatchOfficials`: una designación no es una actuación y no cuenta en las
  cifras ni en las notas. Si cambia, se cambia; si desaparece, se retira. El acta pública la enseña en un partido por
  jugar («Equipo arbitral designado» o «Aún sin designar»); en uno jugado, el equipo arbitral leído o, sin él, el
  árbitro que trae el acta.
- Lectura del acta (`AsturfutbolPages.ParseSheet`): titulares y suplentes por equipo con dorsal, sustituciones (fila
  "entra" / fila "sale" con el minuto), tarjetas (por la imagen `tarj_amar` / `tarj_roja`) y goles (tipo por el título
  del icono: normal, penalti, propia puerta; se atribuyen al equipo del goleador). Los minutos jugados se calculan:
  titular desde el 0, suplente desde su entrada, hasta la sustitución, la expulsión o el final
  (`OfficialSheets:Asturfutbol:MatchLength`). Los nombres vienen como "APELLIDOS, NOMBRE" y, en menores, a veces solo
  el nombre de pila.
- Cuándo se consulta (`SyncOfficialSheetCommand`, `OfficialSheetRefresh`): solo si faltan datos de un partido jugado.
  Las actas pendientes se comprueban como mucho una vez al día y las **provisionales** (alineaciones sin goles,
  cambios ni tarjetas porque el árbitro aún no ha cerrado el acta) cada 6 horas; a los 7 días del partido se dan por
  buenas tal como estén (un 0-0 sin cambios ni tarjetas existe). Una vez cerrada, se conserva sin volver a buscar
  correcciones externas. `refresh` y `force` se aceptan por compatibilidad, pero no saltan SQL ni los límites. El
  worker planifica leyendo SQL cada 60 minutos, con lotes de hasta 60 partidos, y descarga progresivamente dentro del
  presupuesto de cada web. `Unavailable` indica que no se localiza el partido (liga sin correspondencia, nombres muy
  distintos).
- **Acta sin cerrar a la vista**: mientras el árbitro no la cierra, la API lo dice allí donde sale el acta o su
  resultado, para que la app lo marque («Acta sin cerrar por el árbitro») y la marca se quite sola al cerrarse.
  `GET /api/matches/{id}/official-sheet` trae con `Provisional` `nextCheckAt` (última consulta + 6 h,
  `OfficialSheetMapper.NextCheck`); los `MatchDto` de la jornada de la liga, de los partidos del equipo y de la
  plantilla, de la agenda (solo los ya empezados) y del acta interna traen `officialSheetProvisional`
  (`IOfficialSheetStore.GetProvisionalMatchIdsAsync`, sin cargar las actas; `null` donde no se mira), y el análisis del
  vídeo, `officialSheetProvisional`. En «Descargas en directo» la fila terminada sale como está ahora su acta
  (`SheetDownloadStatus.Effective`): `provisional` («Sin cerrar», con `sheetCheckedAt` y `sheetNextCheckAt`) aunque se
  descargara como `done`, y `done` en cuanto se cierra; la pasada en segundo plano deja en su registro cada acta que el
  árbitro aún no ha cerrado y cada una que acaba de cerrar, y lo cuenta en el resumen de la ejecución. La vuelta cada
  6 horas es automática en los partidos de equipos con plantilla; en los demás, al abrir el partido con sesión cuando
  ya toca, o con la cola semanal.
- Comparador (`CompareMatchSheetCommand`, `SheetMatcher`): cada línea oficial del equipo de la plantilla se empareja
  con una ficha por las palabras del nombre (sin orden ni tildes) y, en caso de duda, por el dorsal; se comparan
  presencia, titularidad, minutos, goles y tarjetas (el acta oficial no recoge asistencias, tiros ni paradas) y se
  listan las líneas oficiales sin ficha para que el cuerpo técnico las añada.

## Vídeos de partido

Todo lo del vídeo lo atiende el **servicio de vídeo** (`src/Atilen.Videos`), un segundo proceso web de la
solución con las mismas capas, la misma base de datos y las mismas reglas de acceso que la API, para que subir, servir y
comprimir vídeos de varios GB no cargue a la API. Sus rutas van bajo `/media` y acepta el mismo JWT (misma `Jwt:Key`,
emisor y audiencia; en local, los dos proyectos comparten los user-secrets). En Docker es el contenedor `videos`, con
ffmpeg en la imagen; en Visual Studio se arranca junto a la API (puerto 5081). La API conserva la lista de vídeos de un
partido (`GET /api/matches/{id}/videos`), que lleva el estado de la compresión, y
`GET /api/matches/{id}/videos/progress` da solo el estado y el avance de los que ya se ven (una consulta, hasta 20),
para seguir la compresión sin pedir la lista.

**Subida.** El cuerpo técnico vigente sube el vídeo del partido entero o en dos partes (`VideoPart`: `Full`,
`FirstHalf`, `SecondHalf`; nunca mezcladas y cada parte una sola vez por plantilla); el club no sube ni borra vídeos
(403 `squad.club_read_only`). Solo de un partido ya jugado y solo mp4 o webm (los demás formatos no se reproducen en
el navegador) hasta `Videos:MaxSizeMb` (20 GB). El vídeo se llama como el partido («Local vs Visitante dd-mm-aaaa», con
la parte si va en dos), no como el archivo. La subida va **por
trozos y es reanudable**: `POST /media/squads/{id}/matches/{matchId}/video/uploads` abre una sesión
(`VideoUploadSession`, tabla `VideoUploads`, caduca a las `Videos:UploadExpiryHours` sin recibir trozos), los trozos de
`Videos:ChunkSizeMb` (16 MB, lo que admite el Nginx del frontal) se envían en orden a `PUT
/media/squads/{id}/video-uploads/{uploadId}/chunks/{index}` (cuerpo binario; cada trozo se escribe desde el offset ya
confirmado, así un reintento nunca corrompe el temporal) y `…/complete` publica el vídeo; `GET …/video-uploads/{uploadId}`
dice por dónde va para reanudar y `DELETE …/video-uploads/{uploadId}` cancela la subida y borra el temporal. El
`POST …/video` multipart de una sola vez sigue existiendo para archivos pequeños.

**Espacio de vídeo del club.** R2 no tiene tope de gasto, así que lo pone la app: abrir una subida (y la subida de una
vez) comprueba que el archivo quepa en el espacio del club (`ClubVideoSpace.EnsureRoomAsync`, 409
`video.club_storage_full` con lo que ocupa y lo que queda; un equipo sin club, `video.club_required`) y la subida
abierta reserva su tamaño hasta completarse, cancelarse o caducar. Cuenta lo que dice la base (`MatchVideo.SizeBytes`,
que baja al comprimir), no el bucket: la app es la única que escribe en él. Dos subidas que se abren a la vez pueden
pasarse un poco del espacio (no hay bloqueo entre ellas); la siguiente ya no cabe. `GET /media/squads/{id}/video-space`
da al cuerpo técnico lo que queda antes de subir; `GET /media/clubs/me/storage` da a la cuenta del club el resumen, lo
que ocupa cada equipo y cada vídeo y las subidas en curso; y `POST /media/clubs/me/storage/check` lo compara con el
almacén listando solo las carpetas de los archivos del club (`IVideoStorage.ListFolderAsync`, dentro de la carpeta del
entorno), sin devolver claves de archivos. El administrador ve en *Licencias* el espacio y lo ocupado de cada club.

**Dónde se guarda**: siempre en un bucket de **Cloudflare R2** (`IVideoStorage` → `R2VideoStorage`, AWSSDK.S3,
Apache-2.0; sección `Videos:Storage:R2` del servicio de vídeo, el único proceso que toca los archivos; desde el
02-12-2026 no hay almacenamiento en disco). Cada archivo tiene un nombre legible, por club:
`<carpeta del entorno>/clubs/<club>/2026-11-28-ad-lloreda-vs-quintueles-cf-<12 hex>.mp4` (`equipos/<equipo>/…` si el
equipo no tiene club; con `-1a-parte`/`-2a-parte` si va en dos; `VideoKeys` y `VideoObjectNames`). El final aleatorio
evita choques y que se adivine el nombre.

- `R2:AccountId` (en `appsettings.json`: la cuenta es la misma en todos los entornos), `R2:Jurisdiction` (`eu`: bucket
  creado con la jurisdicción de la UE, los datos no salen de ella), `R2:Bucket` y `R2:Prefix` van en
  `appsettings.{Entorno}.json` del servicio de vídeo. La clave de acceso (`R2:AccessKeyId` y `R2:SecretAccessKey`)
  nunca va en el repositorio: user-secrets (para `dotnet run`), o `TT_R2_ACCESS_KEY_ID` y `TT_R2_SECRET_ACCESS_KEY` del
  `.env` del entorno, que `compose.yaml` pasa solo al contenedor de vídeo (la API no la tiene ni la necesita).
  Sin ella, o con el bucket vacío, el servicio de vídeo no arranca (`AddVideoStorageCheck`, solo en ese proceso), y
  `Start-Docker.ps1` lo dice antes de construir nada si el `.env` no la trae.
- **Un bucket de pruebas para tres entornos**: Development, FakeDatos y Pilot usan `atilen-videos-pruebas`, cada
  uno en su carpeta (`R2:Prefix` = `development`, `fakedatos`, `pilot`). Cada entorno solo crea, lee, lista y borra
  dentro de la suya (una clave de fuera da error), así que la revisión del almacén de uno nunca toma por sobrantes los
  vídeos de otro. Production usa su propio bucket, `atilen-videos` (creado con la jurisdicción de la UE), entero para
  ella y sin carpeta (`R2:Prefix` vacío); su token de R2, solo con «Object Read & Write» en ese bucket.
- La subida por trozos es una subida por partes de R2 (cada trozo, una parte: `Videos:ChunkSizeMb` tiene que ser de 5 o
  más), así que el archivo nunca pasa entero por el servidor. Para decidir si comprimirlo, ffprobe y los trozos de
  prueba leen el original por rangos con un enlace firmado de una hora (`ProcessingLinkAsync`, firmado con la dirección
  interna de R2, no la del navegador; si no se puede leer así, se baja entero). Solo si merece la pena, la compresión baja
  el original a la carpeta de trabajo (`processing/` dentro de `Videos:Directory`, en el volumen del entorno: lo único de
  los vídeos que pasa por el disco del servidor, y se vacía al terminar), comprime allí y sube el resultado por partes
  (`R2:PublishPartSizeMb`). Ningún error que se guarda o se registra lleva el enlace (`FfmpegTranscoder.Trim`). El
  navegador ve y descarga el vídeo con un 302 a un enlace firmado del bucket (`R2:LinkMinutes`), y el trabajador de
  análisis lo baja igual (con rangos para reanudar).
- En el bucket conviene una regla de ciclo de vida que aborte las subidas por partes sin terminar a 1 día; no hace
  falta ninguna regla CORS (el reproductor no pide el vídeo con `crossorigin`).

**Compresión.** Un partido entero grabado con un móvil a 1080p pesa unos 6 GB (8 Mbps). Al publicarse, el vídeo queda
`Uploaded` (en cola) y el worker del servicio (`VideoProcessingWorker` → `VideoProcessor` → `FfmpegTranscoder`) lo
recomprime de uno en uno con ffmpeg a **H.264 sin bajar de 1080p** (solo se reduce lo que venga por encima de
`VideoProcessing:MaxHeight`), calidad constante `VideoProcessing:Crf` (22, visualmente igual que el original), preset
`medium`, audio AAC a 128 kbps y `faststart`: entre dos y tres veces menos. Un archivo que ya venga en H.264/MP4 a
1080p o menos y por debajo de `VideoProcessing:SkipBelowKbps` se deja tal cual (`TranscodePlan`). Si se reproduce en el
navegador pero pesa más, **se prueba antes**: se comprimen `VideoProcessing:SampleCount` trozos de `SampleSeconds`
repartidos por el vídeo (3 de 20 s, en el 25, 50 y 75 %) y, si el caudal resultante no ahorra al menos
`MinSavingPercent` (25 %), se deja tal cual («se deja tal cual, comprimirlo solo ahorraría un 6 %» en `/jobs`).
Recomprimir lo que ya viene comprimido (de la cámara, de un editor o de aquí) apenas lo aligera, gasta un par de horas de
CPU y pierde calidad. Los vídeos cortos (menos de tres veces lo que suman los trozos) y los que no se reproducen en el
navegador (otro códec, otro contenedor, más de `MaxHeight`) se comprimen sin probar. Si el comprimido sale igual o más
pesado y el original ya se reproduce en el navegador, se descarta (`DiscardWorkFile`) y se queda el original («se deja
tal cual, comprimido ocupaba más»). Estados (`VideoStatus`):
`Uploaded` → `Processing` (con `progress` en %, leído de `-progress` de ffmpeg y guardado cada pocos segundos; 0
mientras se prepara y 100 mientras se guarda el comprimido, así la página dice en qué fase está y calcula lo que queda)
→ `Ready`, o `Failed` con el motivo (como mucho `VideoProcessing:MaxAttempts` intentos). **En todos los estados
el vídeo se ve y se descarga**: hasta `Ready` se sirve el original; al terminar, tras comprobar con ffprobe que el
comprimido dura lo mismo, se cambia la clave de almacenamiento, se guarda el tamaño original (`OriginalSizeBytes`,
duración y alto) y se borra el archivo subido. Si falla, se conserva el original. Borrar un vídeo que se está comprimiendo
para ffmpeg (`IVideoProcessingSignal`) y descarta lo hecho; la fila lleva un `rowversion`, así que si el compresor y una
petición tocan a la vez el mismo vídeo quien llega tarde se entera (`ConcurrentChangeException`) y no pisa nada. Al
arrancar, lo que quedó `Processing` en la parada anterior vuelve a la cola y se limpia `processing/`. Cada compresión
queda en `JobRuns` como una ejecución del trabajo `video-transcode` («Compresión de vídeos» en `/jobs`, con su resumen:
«CD Vallobín - Real Titánico (partido completo): de 5,9 GB a 2,3 GB (1080p) en 95 min»). Un partido entero a 1080p
tarda alrededor de una hora y media con los dos núcleos del contenedor (`TT_VIDEOS_CPUS`). Sin ffmpeg instalado
(`VideoProcessing:FfmpegPath`), el worker avisa y los vídeos se quedan en cola.

### Análisis del vídeo: la propuesta de acta interna

Cuando un vídeo queda `Ready`, el compresor lo pone en la cola de análisis (`VideoAnalysisQueue`). El servidor no tiene
GPU: analiza el **trabajador de análisis** (`src/Atilen.AnalysisWorker`), un proceso aparte en el equipo con la
GPU que habla con el servicio de vídeo **solo por HTTP(S)** y con su propia clave, en `/media/analyzer`
(`AnalyzerEndpoints` → `VideoAnalysisProcessor`; ver *El trabajador en otro equipo*). Pide un vídeo, lo baja con un
enlace firmado (o, con todo en el mismo equipo, lo lee del volumen de Docker) y lanza, de uno en uno, el analizador
[`Atilen.Analisis`](src/Atilen.Analisis/README.md) (Python + GPU) como proceso externo, desde su carpeta
(`AnalysisJobRunner` → `UvVideoAnalyzer`):

```
uv run --frozen tt-analisis analizar <vídeo> --salida <carpeta>/<vídeo> --equipos "<nuestro>,<rival>"
       [--plantillas <salida>/plantillas.json] [--campo LxA] --sin-clips --progreso --camara movil --exigir-gpu [--segmento 20:00-25:00]
```

La carpeta de salida es `<Videos:Directory>/analysis` si lee del volumen y `%LOCALAPPDATA%\Atilen\analizador\<Entorno>\analisis`
si baja el vídeo (la copia va a `…\descargas`). El trabajador pide (`POST /media/analyzer/jobs/claim`), avisa de cómo va
(`…/report`, como mucho uno cada 2 s, con el avance, la etapa y las líneas nuevas del registro, sin las rutas de su
equipo, que dirían el usuario de Windows) y devuelve el resultado
(`…/result`) o el fallo (`…/failure`); la respuesta a cada aviso le dice si seguir, pausar o parar.

- **`MatchVideoAnalysis`** (tabla `MatchVideoAnalyses`, uno por vídeo): `Pending` → `Running` (con `Progress`, que el
  trabajador lee de las líneas `##progreso N` del analizador y manda en sus avisos; el servidor lo guarda cada pocos
  segundos) → `Ready`, o `Failed` con el motivo, o `Cancelled` si lo cancela el cuerpo técnico (en cola o a medias: el
  trabajador lo sabe en la respuesta a su siguiente aviso, `Stop`: para sin devolver nada y lo dice con `…/release`, que
  solo cierra su ejecución), o `Paused` si lo para el
  cuerpo técnico (a medias, la respuesta es `Pause` y el analizador espera donde va sin perder lo hecho; en cola, no se
  entrega hasta que se reanude). Guarda
  la carpeta de salida, **quién analizó** (`AnalyzerName` + `AnalyzerVersion`, p. ej. «Ojeador 1.0.0», del bloque
  `analizador` de `analisis.json`; los análisis anteriores, sin nombre, son «Ojeador 0.x»), los modelos con su
  entrenamiento, motor y huella (`Weights`, que la API solo da al administrador), `acta-propuesta.json` tal cual
  (compacto) y la
  **calidad**: fotogramas analizados, % con balón, % con el campo calibrado y % de fotogramas que se pudieron leer del
  archivo (`ReadFramesPct`, `pct_leido` del analizador; por debajo de 35 %, 50 % y 95 % la propuesta va con aviso, y por
  debajo de 50 % leído el análisis falla: el archivo está dañado o cortado). El mejor recorte de cada jugador seguido va a `MatchVideoAnalysisCrops` (JPEG de un par de KB; el
  trabajador los manda con el resultado, hasta 12 MB entre todos), así la API los sirve sin depender de ningún disco.
- **Campo**: las medidas son las del equipo **local** (`Team.Profile.PitchLengthM/WidthM`), que apunta su club en la
  ficha del equipo; sin ellas el analizador calibra con su campo genérico de 120 × 70 m y la propuesta lo dice.
- **Nunca frena la compresión**: es otra cola y otro proceso, en otro equipo. Si no hay `uv`, no existe la carpeta del
  analizador o no hay GPU (`--exigir-gpu`, código de salida 3), el análisis queda `Failed` con un mensaje claro y se
  puede volver a pedir. Al eliminar el vídeo se borran el análisis y los recortes (y el archivo de R2); el
  trabajador recibe `Stop` en su siguiente aviso (la descarga ya no abre), para el analizador y, en su limpieza de cada
  hora (`POST /media/analyzer/videos/gone`), borra su copia del vídeo y su salida.
- **Fallos y reintentos**: un fallo del propio análisis (`VideoAnalysisException`: sin GPU, vídeo ilegible, propuesta
  de una versión que la app no entiende, JSON con NaN, analizador colgado) es definitivo → `Failed`. Uno pasajero (la
  red, el disco, un enlace de descarga caducado) vuelve a la cola con el motivo a la vista mientras queden intentos
  (`Analysis:MaxAttempts`, 2); una descarga cortada sigue donde se quedó (`Range`). Si el analizador termina con error,
  su salida de error entera queda en el registro y en `stderr.txt` de la carpeta de salida. Un analizador que pasa
  `AnalysisWorker:InactivityMinutes` (15) sin escribir nada se da por colgado y se mata con todo su árbol; en Windows,
  además, los procesos hijos (`uv`, `python`) van en un Job Object y mueren con el trabajador aunque se cierre la
  ventana. Un resultado que no se puede entregar (el servidor no contesta) se reintenta hasta una hora; uno que el
  servidor rechaza (no cabe o no lo puede leer) da el análisis por fallido.
- **Arrendamiento**: el análisis en marcha guarda quién lo lleva (`WorkerId`, «nombre@equipo:PID»: el nombre de su
  clave y su proceso) y un latido (`HeartbeatAt`), que renueva cada aviso del trabajador (pregunta cada 3 s si sigue;
  el servidor lo apunta como mucho cada 15 s si no trae nada nuevo). Lo que pasa `Analysis:LeaseMinutes` (10) sin
  avisos vuelve a la cola (el intento cuenta: tras el último, `Failed`). El primer latido de un proceso (`fresh`)
  devuelve a la cola, sin esperar, lo que dejara a medias otro proceso de ese trabajador en ese equipo
  (`Start-Analyzer.ps1` no deja dos a la vez). Así nunca se retoma lo que otro trabajador vivo está analizando, y uno
  que vuelve de un corte de red sigue con lo suyo (si lo pide otra vez, se le vuelve a entregar con otro enlace). Al
  parar el trabajador, lo que estaba a medias vuelve a la cola sin contar el intento (`POST …/release`).
- **¿Hay analizador?**: cada trabajador conectado late cada 30 s (`POST /media/analyzer/heartbeat`, que se guarda en
  `VideoAnalyzerHeartbeats`, uno por `WorkerId`; `DELETE` al pararse). `GET …/video-analysis` devuelve
  `analyzerOnline` (alguno en los últimos 2 minutos) y `analyzerSeenAt`, y el acta interna avisa si hay vídeos
  esperando y ningún analizador encendido.
- Cada análisis queda en `JobRuns` como una ejecución de `video-analysis` («Análisis de vídeos» en `/jobs`: «CD Vallobín -
  Real Titánico (partido completo): 27 jugadores seguidos, balón a la vista en el 19,3 % de los fotogramas y campo
  calibrado en el 66,9 %, en 5 min con Ojeador 2.4.0»). La abre el servidor al entregar el vídeo y la cierra con el
  resultado, el fallo o, si se cancela o el trabajador se para a medias, como detenida o interrumpida (el trabajador
  devuelve su `jobRunId`).
- **La API** (`Application/Videos/Analysis`) enseña la propuesta y la vuelca. Si el partido tiene acta oficial (también
  provisional), el servicio de vídeo manda en el trabajo los que jugaron por lado, con dorsal y minutos
  (`VideoAnalysisProcessor.Roster` → `AnalyzerJob.Roster`, que el trabajador escribe en `plantillas.json`, con la parte
  del vídeo y lo que dura cada parte), y el
  analizador lee el dorsal de cada jugador en el vídeo (PARSeq) y deja la propuesta en su versión 2: una línea por
  jugador identificado (identificador `900000 + equipo·1000 + dorsal`, con `dorsal`, `nombreActa` y `confianzaDorsal`)
  y el `lado` del acta de cada equipo. Con eso la API propone el equipo del club (`suggestedOurTeam`) y la ficha de cada
  jugador (`suggestedSquadPlayerId`: la que `SheetMatcher` cruza con la línea del acta de su lado que lleva ese
  dorsal; un dorsal repetido en el acta no propone a nadie); el cuerpo técnico solo corrige. Sin acta, el analizador
  separa dos equipaciones sin saber cuál es la del club: lo dice el cuerpo técnico (`ourTeam`), que además asigna cada
  jugador seguido («tracklet»; un jugador tiene varios, porque se corta al perderlo de vista) a una ficha. `POST …/apply` escribe con
  `MatchSheetWriter`, el mismo camino que `PUT …/sheet` y `PUT …/team-stats`, en nombre de quien lo vuelca:
  posesión, tiros, tiros a puerta, córners, saques de banda y saques de puerta (cada uno, el valor del equipo y el del
  rival) y, por ficha, tiros, tiros a puerta, paradas, recuperaciones, pérdidas y pases, sumando sus tramos y las dos
  partes del partido (la posesión, ponderada por lo analizado). La posesión llega con su **confianza**
  (`possessionConfidence`: alta, media o baja; el analizador la mide solo sobre el tiempo con balón visto o interpolado,
  `possessionBallPct`): con confianza baja se enseña en la propuesta, pero no entra en la media ni se vuelca
  (`VideoProposalTeam.UsablePossessionPct`). Reglas (`VideoSheetMerge`): un cero de la propuesta
  nunca borra lo apuntado; lo que cambiaría un valor del acta exige `overwrite = true` (si no, 409 con la lista «tiros
  de Pelayo (6 → 4)»); los goles solo se apuntan a quien no tenga ninguno; una línea nueva se crea con los minutos que
  se ha visto al jugador. Volver a analizar olvida la propuesta y las asignaciones, nunca el acta.
- **Configuración**. En la API, `Analysis:Enabled` dice si se admiten peticiones de análisis (true en Development y
  FakeDatos; en Pilot y Production, `TT_ANALYSIS_ENABLED` del `.env`). En el servicio de vídeo (`Analysis:*`): `Enabled`
  (el mismo valor; el compresor encola cada vídeo al terminar), `MaxAttempts` (2), `LeaseMinutes` (10),
  `DownloadLinkMinutes` (360: lo que vale el enlace firmado de la descarga) y `Workers`, los trabajadores que pueden
  entrar, cada uno con `Name` y `KeyHash` (la huella SHA-256 de su clave; en Development y FakeDatos, la de la clave de
  pruebas; publicado, `TT_ANALYZER_NAME` y `TT_ANALYZER_KEY_HASH`). En el trabajador (`AnalysisWorker:*`, en
  `src/Atilen.AnalysisWorker/appsettings.{Entorno}.json`): `Server` (la dirección de la app; en local
  `http://127.0.0.1:8180`), `Key` (solo la de pruebas de los entornos locales; la de publicación la pone
  `Start-Analyzer.ps1`), `UvPath` (admite variables de entorno: `%APPDATA%\Python\Python314\Scripts\uv.exe`),
  `Directory` (carpeta del analizador, `../Atilen.Analisis` desde el proyecto), `WorkDirectory` (su carpeta,
  `%LOCALAPPDATA%\Atilen\analizador\<Entorno>`, donde baja los vídeos y deja la salida), `Segment` (solo un
  tramo, para probar:
  `AnalysisWorker__Segment=20:00-25:00`), `Camera`, `RequireGpu`, `PollSeconds` (cada cuánto pide trabajo con la cola
  vacía), `TimeoutMinutes` e `InactivityMinutes`. Una petición sin nadie que la atienda espera en cola, y la app lo dice.
- **En Docker el analizador no corre**: la imagen del servicio de vídeo solo lleva .NET y ffmpeg; comprime, encola y
  reparte (`Analysis:Enabled` y las huellas salen de su `appsettings.{Entorno}.json`), pero no analiza. Quien analiza es
  el trabajador, que arranca **`Start-Analyzer.ps1`** en el equipo con la GPU (`dotnet run --project
  src\Atilen.AnalysisWorker`). En Development y FakeDatos va con la clave de pruebas contra `TT_PUBLIC_URL` del
  `.env` (`http://127.0.0.1:8180`) y, como en cualquier otro equipo, baja cada vídeo por la app (302 al enlace firmado
  de R2): ya no hay carpeta compartida con el volumen de Docker. Además: `-Environment FakeDatos|Development|Pilot|Production`,
  `-Server https://…` y `-Segment 20:00-25:00` para probar; `-Database`, `-Port`, `-Download` y `-VideosDirectory` ya
  no hacen nada. Antes de arrancar comprueba, y dice qué falta: `uv`, `uv sync --frozen` del analizador, que torch vea
  CUDA y los pesos de `modelos/`. Solo uno por entorno a la vez (mutex
  `Local\Atilen.Analizador.<Entorno>`), y su salida queda en `%LOCALAPPDATA%\Atilen\analizador-<entorno>.log`.
  **`Start-Docker.ps1 -Environment FakeDatos|Development` lo lanza solo** en una ventana minimizada si encuentra
  `nvidia-smi` y `uv` y no hay ya uno en marcha (`-NoAnalyzer` para no lanzarlo). El vídeo bajado y la salida se
  quedan en la carpeta del trabajador hasta que el club borra el vídeo.
- **Visor del Ojeador** (`Start-Visor.ps1`, o doble clic en `Visor-Ojeador.cmd`): un programa aparte, en una ventana
  propia de este equipo, para ver encima del vídeo lo que hizo el analizador en cada análisis (jugadores, balón, campo
  y cómo salen las estadísticas). Lee las carpetas de salida de la carpeta del trabajador
  (`%LOCALAPPDATA%\Atilen\analizador\<entorno>\analisis`) y las de prueba del analizador (y, si quedan, las de
  antes del 02-12-2026 en el volumen de Docker, por `\\wsl.localhost`); no toca la app ni la base. Ver el [README del analizador](src/Atilen.Analisis/README.md#el-visor-del-ojeador-25-11-2026).

#### El trabajador en otro equipo

En la beta la app va en un servidor sin GPU y el trabajador se queda en el equipo con la GPU (o, más adelante, en una
GPU en la nube bajo demanda). No necesita nada del servidor salvo su dirección pública: ni la base (SQL Server nunca
se abre a internet), ni su disco, ni otra puerta que el HTTPS de la web, por la que el Nginx del frontal reenvía
`/media` al servicio de vídeo. Para montarlo:

1. En el equipo con la GPU, `.\New-AnalyzerKey.ps1 -Environment Production` (o `Pilot`; `-Name` para otro nombre que
   el del equipo). Crea una clave aleatoria, la guarda cifrada con DPAPI para ese usuario de Windows en
   `%LOCALAPPDATA%\Atilen\analizador-<entorno>.clave` y escribe solo lo que va en el servidor: el nombre del
   trabajador y la huella SHA-256 de la clave, nunca la clave.
2. En el servidor, en `.env.production`: `TT_ANALYSIS_ENABLED=true`, `TT_ANALYZER_NAME` y `TT_ANALYZER_KEY_HASH`, y
   volver a crear los contenedores `api` y `videos` (`compose.production.yaml` los pasa a `Analysis:Enabled` y
   `Analysis:Workers:0`).
3. En el equipo con la GPU, `.\Start-Analyzer.ps1 -Environment Production -Server https://<dirección de la app>`.

Cada llamada lleva `Authorization: Analyzer <clave>` y `X-Analyzer-Instance: <equipo>:<proceso>`
(`AnalyzerAuthenticationHandler`, que compara la huella en tiempo constante). La clave solo abre `/media/analyzer` y la
descarga de los vídeos que ese trabajador tiene asignados, y el token de una cuenta no entra ahí. El enlace de la
descarga lo firma el servidor (HMAC con una subclave de `Jwt:Key`), caduca a los `DownloadLinkMinutes` y solo vale
mientras el análisis sea de quien lo pide. Para cambiar la clave: `New-AnalyzerKey.ps1 -Force` y la huella nueva en el
`.env`; para retirarla, quitar la huella. La clave de pruebas de Development y FakeDatos va en el repositorio, que es
público: solo vale porque esos entornos escuchan únicamente en el loopback del equipo y sus `appsettings` nunca llegan a
Pilot ni a Production (un test lo comprueba). No abras FakeDatos ni Development por un túnel. El Nginx limita cada petición a 20 MB: el resultado lleva solo la propuesta y
los recortes (hasta 12 MB), nunca el vídeo. Si se corta la red, el trabajador reintenta con esperas crecientes y
respeta los `429` del límite de llamadas (`Retry-After`); lo que tenía a medias sigue siendo suyo mientras no pase el
alquiler. Las rutas, con ejemplos, en `Atilen.Api.http` (*Trabajador de análisis*).

**Acceso** (`VideoAccess`): un vídeo nunca es público. Lo ven la plantilla que lo subió (club, cuerpo técnico vigente y
jugadores vinculados: `Owner`), el administrador (`Admin`) y quien tenga un pase del partido que lo incluya (`Pass`);
de una plantilla pública se puede pedir el acceso al club (`Locked`). Descargan el archivo el club, el cuerpo técnico y
los pases con descarga. Lo borra solo el cuerpo técnico vigente (`DELETE /media/videos/{id}`): el club consulta la
plantilla pero no la lleva, así que la lista no le ofrece «Eliminar» (`CanDelete`) y el borrado le responde 403
`squad.club_read_only`. Como el reproductor no puede enviar el JWT, `POST /media/videos/{id}/ticket` emite un ticket
de vida deslizante (`Videos:TicketMinutes`, tope `Videos:TicketMaxHours`, en memoria del servicio) y
`GET /media/videos/{id}/stream?ticket=` sirve el archivo con soporte de rangos (206); la descarga tiene su propio ticket
(`…/download-ticket` y `…/download?ticket=`). Con los vídeos en R2 las dos rutas comprueban el ticket igual y responden
302 a un enlace firmado de R2 (`R2:LinkMinutes`, 240: cubre un partido con pausas; el de descarga, con el nombre del
partido), y el navegador pide allí los rangos: el vídeo no pasa por el servidor. Por eso la CSP del frontal deja
`media-src https://*.r2.cloudflarestorage.com`. Todas las rutas pasan por la puerta de licencias del equipo que subió el
vídeo. La retransmisión en directo queda para más adelante.

**Vídeos en la administración** (`/jobs` → «Vídeos», 02-12-2026). Rutas del servicio de vídeo, no de la API (el almacén
y sus claves solo los tiene él), con la política del administrador:

| Método | Ruta | Para qué |
|---|---|---|
| GET | `/media/admin/videos` | Todos los vídeos publicados con club, equipo, quién lo subió, estado, lo que ocupa y ocupaba, personas que lo han visto, estado del análisis y clave del archivo; totales, subidas sin cerrar, espacio libre (null en R2) y dónde se guardan |
| POST | `/media/admin/videos/{id}/ticket` | Ticket de reproducción para el administrador (sin pase ni descarga; no cuenta como visualización). Va aquí porque con su token las rutas de las cuentas solo admiten lecturas |
| GET | `/media/admin/videos/storage` | Revisión del almacén: recorre la carpeta o el bucket (sin `uploads/`, `processing/` ni `analysis/`) y lo cruza con la base: archivos sobrantes (sin vídeo ni subida que los use; `canDelete` si llevan más de 24 h) y vídeos cuyo archivo falta |
| POST | `/media/admin/videos/storage/orphans/delete` | Borrar hasta 500 sobrantes; cada clave se vuelve a comprobar en el momento y lo que ya no cumple vuelve en `skipped` |

**Visualizaciones** (`MatchVideoView`, tabla `MatchVideoViews`, 01-12-2026): una fila por persona y vídeo (índice único
`VideoId` + `UserId`, con el perfil de jugador, técnico o club que lo vio, la primera y la última vez, cuántas veces y si
lo vio con un pase). El contador de la lista de vídeos (`MatchVideoDto.Views`) son **personas distintas**, y lo ve todo
el que puede ver el vídeo (`null` para los demás). La reproducción la apunta el servicio de vídeo con
`POST /media/videos/{id}/views` (cuerpo `{ "ticket": "…" }`): el ticket tiene que ser de reproducción, de ese vídeo y de
quien llama, y con al menos `Videos:ViewMinSeconds` (5 s) desde que se dio; si no, 403 o 422. El acceso se vuelve a
mirar en ese momento (un pase revocado ya no cuenta). El frontal la manda cuando el reproductor lleva 10 s de vídeo
avanzando reproduciéndose (los saltos no cuentan), así que abrirlo no es verlo. Volver a verlo dentro de
`Videos:ViewRepeatMinutes` (30) desde la última vez solo mueve la última vez; pasado ese margen, suma una en «veces».
**No cuentan** quien lo subió ni el club del equipo, ni el administrador. Quién lo ha visto
(`GET /media/videos/{id}/views`, `MatchVideoDto.CanSeeViewers`) solo lo ven la cuenta que lo subió, mientras siga en el
cuerpo técnico, y el club del equipo; al resto, 403 `video.viewers_owner_only` (y nunca ids ni correos: nombre, tipo de
cuenta, con pase o no, primera y última vez y veces). Las visualizaciones se borran con el vídeo (y en cascada con su
perfil); dos primeras reproducciones a la vez de la misma persona chocan con el índice único (409) y cuentan una.

## Docker

La API, el servicio de vídeo y el frontal se levantan en contenedores con sus imágenes, unidos por la red
`atilen-net`: el Nginx del frontal ([Atilen-Front](https://github.com/diegoesp10/Atilen-Front))
reenvía `/api` al contenedor `api` y `/media` al contenedor `videos`, así que la web, la API y el servicio de vídeo
comparten origen. Con Docker Desktop en modo Linux:

```powershell
.\Start-Docker.ps1                                   # desarrollo: API en Development (base según TT_DEV_DATABASE)
.\Start-Docker.ps1 -Database Local                    # desarrollo con el SQL Server de Windows (la base de Visual Studio)
.\Start-Docker.ps1 -Database Container                # desarrollo con un SQL Server propio en un contenedor
.\Start-Docker.ps1 -Database Local -WithJobs          # desarrollo con la base de Visual Studio y los trabajos por horario
.\Start-Docker.ps1 -Environment FakeDatos            # datos falsos: base atilen_DatosFake (clubes inventados)
.\Start-Docker.ps1 -Environment Production           # publicación: secretos de .env.production
.\Start-Docker.ps1 -Environment Production -WithDatabase   # publicación con el SQL Server en este equipo
.\Start-Docker.ps1 -Environment Pilot                # piloto con clubes: publicación con la base atilen_Piloto
.\Start-Docker.ps1 -SkipBuild                         # reutiliza las imágenes
.\Start-Docker.ps1 -ReplaceData                       # vuelve a copiar escudos y fotos de src/Atilen.Api/data
.\Start-Docker.ps1 -Environment FakeDatos -NoAnalyzer # sin lanzar el analizador de vídeo (Start-Analyzer.ps1)
```

En Development y FakeDatos, si el equipo tiene GPU de NVIDIA (`nvidia-smi`) y `uv`, el script lanza al final
`Start-Analyzer.ps1` en una ventana minimizada (si no hay ya uno de ese entorno en marcha) para que los vídeos se
analicen sin más pasos. En Pilot y Production no: el trabajador va en el equipo con la GPU, con su propia clave (ver
*El trabajador en otro equipo*).

Desde el repositorio del frontal, su `Start-Docker.ps1` arranca también la API (mismo entorno) si no está en marcha.

| | Desarrollo (`compose.development.yaml`) | Publicación (`compose.production.yaml`) |
|---|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Development` (`appsettings.Development.json`): `/docs`, errores detallados, clave JWT de desarrollo | `Production` (`appsettings.Production.json`): sin `/docs` (salvo `OpenApi:Enabled` con Basic Auth) |
| Base de datos | `-Database Local`: el SQL Server de Windows del equipo por `host.docker.internal,1433` con el login de `scripts/local-sql-login.sql` (misma base que Visual Studio, sin SQL en Docker). `-Database Container`: SQL Server 2022 Developer en `atilen-db`, volumen `atilen-dev-sql`, desde SSMS en `127.0.0.1,14333` (usuario `sa`) | Externa (`TT_DB_CONNECTION`) o, con `-WithDatabase`, SQL Server Express en `atilen-db` sin puertos publicados (volumen `atilen-sql`) |
| Secretos | `.env.development`, que genera el script la primera vez (contraseña de `sa` aleatoria); la de `/jobs` sale de los user-secrets | `.env.production` (copia de `.env.example`): cadena de conexión, `TT_JWT_KEY`, `TT_ADMIN_PASSWORD`, `TT_PUBLIC_URL`, claves de Stripe, usuario y contraseña del SMTP (`TT_SMTP_USER`, `TT_SMTP_PASSWORD`) |
| Ficheros (escudos, fotos, vídeos) | Volumen `atilen-dev-data` | Volumen `atilen-data` |
| Claves de Data Protection (solo la API) | Volumen `atilen-dev-keys` | Volumen `atilen-keys` |
| Correos | No salen: cada uno queda como `.eml` en `mail/` del volumen de datos (el script dice al acabar dónde) | Por SMTP (*Correo*) |

**Piloto** (`-Environment Pilot`, `compose.pilot.yaml` encima de `compose.production.yaml`): la API en `Pilot`
(`appsettings.Pilot.json`), lo mismo que publicación (`/jobs` con Microsoft Authenticator, sin `/docs`, todos los
trabajos por horario) para que unos clubes lo
prueben desde este equipo abriendo la web con un túnel (`cloudflared tunnel --url http://127.0.0.1:8180`). Usa su
propia base, `atilen_Piloto`, en el SQL Server de Windows con el login `atilen_app` (la contraseña se toma
de `.env.development`), y su volumen `atilen-pilot-data`. `.env.pilot` se genera la primera vez (clave JWT
aleatoria; `TT_PUBLIC_URL` es la del túnel cuando sea fija) y la contraseña de `/jobs` sale de los user-secrets. Como
todas las visitas llegan por el túnel y Nginx, la IP del visitante se lee dos saltos atrás en `X-Forwarded-For`
(`ReverseProxy:ForwardLimit: 2`), y la que pudiera inventar el cliente más a la izquierda no cuenta. La base se creó como copia de la de desarrollo (`BACKUP ... WITH COPY_ONLY` y
`RESTORE ... WITH MOVE`); sus contadores de peticiones a asturfutbol.es son aparte, así que mientras corre el piloto no
conviene que la API de Visual Studio lance también los scrapeos de actas.

- Para usar el SQL Server local, la API del contenedor (Linux) no puede entrar con la autenticación de Windows: en el
  servidor hay que activar la autenticación mixta y TCP/IP (puerto 1433) y crear el login con
  `scripts/local-sql-login.sql`; su contraseña va en `TT_LOCAL_SQL_PASSWORD` de `.env.development` y
  `TT_DEV_DATABASE=Local` lo deja por defecto. Las dos API (Visual Studio y Docker) pueden compartir la base: el
  historial de trabajos y los contadores de peticiones a las webs están en SQL. Aun así, con `-Database Local` la API
  del contenedor no lanza scrapeos por horario (se lanzan a mano desde su `/jobs`), para no duplicar los de Visual
  Studio: el script añade `compose.nojobs.yaml`, que pone a 0 la sincronización de las ligas (y con ella los árbitros,
  las plazas, los campos y las crónicas) y los barridos de actas (y con ellos las del fin de semana y las sanciones del
  comité). `-WithJobs` los activa.
- Memoria acotada: API 512 MB, servicio de vídeo 2 GB y dos núcleos para ffmpeg (`TT_VIDEOS_MEMORY`,
  `TT_VIDEOS_CPUS`), SQL Server del contenedor 1 GB de uso interno (1,5 GB de contenedor) y web 64 MB
  (`TT_API_MEMORY`, `TT_SQL_MEMORY_MB`, `TT_SQL_CONTAINER_MEMORY`).
- La API y el servicio de vídeo escuchan en el 8080 de su contenedor y solo se publican en el loopback
  (`127.0.0.1:8181` y `127.0.0.1:8182`); los visitantes entran por la web (`127.0.0.1:8180`). `GET /api/health` y
  `GET /media/health` comprueban cada proceso y su conexión con SQL Server (lo usa Docker). El contenedor `videos`
  (`Dockerfile.videos`, Alpine con ffmpeg) arranca cuando la API ya está sana, porque las migraciones las aplica ella, y
  comparte su volumen de datos.
- En el contenedor `ReverseProxy:Enabled = true`: la API lee la IP y el esquema del visitante de `X-Forwarded-*` y no
  redirige a HTTPS (el TLS lo pone quien publique la web, p. ej. un túnel de Cloudflare como en el portfolio).
- La imagen es Alpine con ICU y `tzdata` (cultura `es-ES`, hora de `Europe/Madrid`), usuario sin privilegios y sistema
  de ficheros de solo lectura salvo `/app/data`, `/app/keys` (claves de Data Protection, en un volumen solo de la API)
  y `/tmp`. Las migraciones se aplican al arrancar.
- Las claves de las notificaciones push (VAPID) las genera el script la primera vez en el `.env` del entorno, si
  faltan (publicación las trae en `.env.production`), y `compose.yaml` las pasa a la API con `TT_PUBLIC_URL` como
  contacto: ver *Notificaciones push*.
- La primera vez, el script copia al volumen los escudos y fotos de `src/Atilen.Api/data` (nunca entran en la
  imagen). La base de desarrollo empieza vacía: la sincronización con futbolasturiano.es la llena sola al arrancar.

```powershell
docker compose -f compose.yaml -f compose.development.yaml --env-file .env.development ps
docker compose -f compose.yaml -f compose.development.yaml --env-file .env.development logs -f api videos
docker compose -f compose.yaml -f compose.development.yaml --env-file .env.development down   # conserva los volúmenes
docker build --target test .                                                                # tests dentro de la build
docker build -f Dockerfile.videos --target test .                                           # la compresión real con ffmpeg
```

## Configuración y secretos

### Dónde está la configuración de cada entorno

Cada entorno es un `ASPNETCORE_ENVIRONMENT` con su `src/Atilen.Api/appsettings.{Entorno}.json` encima de
`appsettings.json`, que tiene lo común y los valores de publicación (el servicio de vídeo tiene los suyos en
`src/Atilen.Videos`, con lo mismo que necesita: conexiones, JWT, límites de los vídeos y `VideoProcessing`; un
test comprueba que coinciden con los de la API en cada entorno; el trabajador de análisis, los suyos en
`src/Atilen.AnalysisWorker`, sin conexiones ni JWT). Cada fichero de entorno lleva solo lo que cambia, y
ninguno lleva secretos: esos van en los user-secrets (Visual Studio) o en los `.env.*` (Docker), que no se versionan.

| Entorno | Se arranca con | Lo que lo distingue | Secretos y lo propio de Docker |
|---|---|---|---|
| `Development` | Visual Studio (perfiles `http`/`https`) o `.\Start-Docker.ps1` | `appsettings.Development.json`: base `Atilen`, `/docs` abierto, sin MFA, sin bloqueo de cuenta por intentos fallidos, clave JWT de desarrollo y todos los trabajos por horario; puede descargar los datos reales | user-secrets; en Docker `compose.development.yaml` y `.env.development` (con `-Database Local` y sin `-WithJobs`, además `compose.nojobs.yaml`: trabajos solo a mano) |
| `FakeDatos` | Visual Studio (perfil `FakeDatos`) o `.\Start-Docker.ps1 -Environment FakeDatos` | `appsettings.FakeDatos.json`: como desarrollo (sin MFA ni bloqueo de cuenta) con la base `atilen_DatosFake` (clubes, plantillas y actas internas inventados); descarga los datos reales como los demás | user-secrets; en Docker `compose.fakedatos.yaml` y `.env.fakedatos` |
| `Pilot` | `.\Start-Docker.ps1 -Environment Pilot` | `appsettings.Pilot.json`: como publicación (MFA, sin `/docs`, todos los trabajos; puede descargar los datos reales), pasarela de licencias simulada y el limitador con la IP que manda el túnel | `compose.production.yaml`, `compose.pilot.yaml` y `.env.pilot` |
| `Production` | `.\Start-Docker.ps1 -Environment Production` | `appsettings.Production.json`: MFA del administrador, licencias con Stripe (`Licensing:Provider = stripe`: no arranca sin sus claves del modo real), pases solo gratis hasta conectar Stripe Connect (`Passes:SimulatedPayments = false`) y puede descargar los datos reales; el correo, por el SMTP de Zoho a todos como el piloto (desarrollo y datos falsos, solo a `@atilen.com`) | `compose.production.yaml` y `.env.production` (copia de `.env.example`) |

Lo que se cambia desde la administración se guarda en una base de datos: los precios y la prueba de las licencias, el
catálogo de cookies o las palabras prohibidas, en la de cada entorno; qué abarca la pasada automática de las ligas, en
la de datos reales (ver abajo). En el código, `IsLocalDevelopment()` (Development y FakeDatos) es lo que .NET solo
hace en Development: leer los user-secrets, publicar `/docs` sin contraseña y no redirigir a HTTPS.

**En qué entorno está la API que corre.** En Docker, el contenedor lleva el entorno en el nombre
(`atilen-api-development`, `-fakedatos`, `-pilot` o `-production`, y lo mismo `atilen-videos-*`; lo pone
cada `compose.{entorno}.yaml`), así que
lo dicen `docker ps`, Docker Desktop y el final de `Start-Docker.ps1`. Solo hay uno a la vez: cambiar de entorno
recrea el contenedor con el nombre nuevo, y el `Start-Docker.ps1` del frontal avisa si la API en marcha no es la del
entorno pedido (no la cambia sola, por si es el piloto). En Visual Studio es el perfil elegido (`http`/`https` →
Development, `FakeDatos` → FakeDatos). En los dos casos el log de arranque lo escribe: `Hosting environment: …`.

```powershell
docker ps --filter name=atilen-api --format "{{.Names}}"
```

### Datos reales compartidos

Lo público de las webs vive en una base propia, **`atilen_DatosReales`**, que comparten todos los entornos:
ámbitos, ligas, temporadas, equipos, partidos y resultados, campos, clasificaciones y plazas, la plantilla publicada,
los árbitros (designados y de cada partido), las actas oficiales con su cuerpo técnico, las sanciones del comité y las
lesiones que cuentan las crónicas, más el estado de sus descargas (registro y límites de peticiones, sesión de la
federación, cola de actas, ajustes de la pasada de las ligas, escudos descargados y lo ya mirado de sanciones y
crónicas). La lista está en `RealData/RealDataModel.cs`. Tiene su modelo y sus migraciones
(`RealDataDbContext`, `Persistence/RealDataMigrations`). La base de cada entorno se queda con lo de la app (usuarios,
clubes, licencias, plantillas y actas internas, lesiones, vídeos, notas a los árbitros…) y una **copia** de los datos
reales con los mismos Id.

- **Quién descarga.** Solo un proceso a la vez: el que tiene el bloqueo de la base real (`sp_getapplock` de sesión en
  `RealDataLease`). Todos los entornos pueden (`RealData:Ingest` en Development, FakeDatos, Pilot y Production), así
  que descarga el que esté en marcha; si hay varios, el primero que arrancó, y si se para, el bloqueo se suelta y lo
  coge otro en un minuto. Sus trabajos (datos de las ligas, actas, actas del fin de semana, árbitros, plazas, campos,
  sanciones del comité y crónicas) escriben
  directamente en la base real (`RealDataAmbient`), con su historial y sus llamadas; los límites de peticiones a las
  webs también están ahí, así que cambiar de entorno no los reinicia. Lo poco del entorno que una descarga necesita
  (qué equipos tienen plantilla, para pedir sus actas a la federación) lo lee por `IEnvironmentData`, de la base del
  entorno. `/jobs` dice qué entorno descarga; en los
  demás, lanzarlos avisa de que se hace desde ese entorno.
- **La copia.** Cada entorno tiene el trabajo «Datos reales» (`RealDataCopier`), cada `RealData:CopyMinutes` (5), al
  arrancar (a los 5 segundos) y en cuanto termina una descarga en ese proceso: trae lo nuevo en una sola transacción
  sobre una foto fija de la base real, sin peticiones a ninguna web. Un entorno parado no copia nada, claro: lo que se
  descargó mientras tanto le llega en cuanto arranca. Respeta lo de cada entorno: el escudo que sube un club, las medidas del
  campo que apunta (`Teams.Profile_Pitch*`; la base real tiene las columnas, siempre vacías), las fichas que
  gestiona el club (con su foto y si están ocultas) y lo que ya no está en la base real pero el entorno usa (un partido
  con acta interna, un árbitro con notas). Los escudos descargados se escriben en los ficheros de cada entorno.
- **Lo que pide un usuario.** Un acta que falta se pide a la cola compartida (`SheetDownloads`) y la descarga el entorno
  que tiene el bloqueo; llega con la siguiente copia.
- **Lo que cambia la administración** de los datos reales (ajustes de la pasada, cola de actas, temporada en curso,
  importar un escudo) se hace contra la base real (`IRealData`) y se copia enseguida.
- **Conexión.** `ConnectionStrings:RealData`: en Visual Studio, la de `appsettings.Development.json` o
  `appsettings.FakeDatos.json`; en Docker la arma `Start-Docker.ps1` en el mismo SQL Server que la base del entorno
  (`TT_REAL_DB_CONNECTION`, también en `.env.production`). El login `atilen_app` necesita `db_owner` en ella
  (`scripts/local-sql-login.sql`).
- **Crearla.** Se creó el 03-11-2026 desde la base de desarrollo, que era la más al día, arrancando una vez con
  `--RealData:SeedFromThisEnvironment=true`: si la base real está vacía, se llena con los datos reales de la base del
  entorno (sin lo de los clubes) y con el estado de sus descargas, antes de que la migración del entorno quite esas
  tablas.

### Claves

- `Jwt:Key` (mínimo 32 caracteres) solo está definida en `appsettings.Development.json` y `appsettings.FakeDatos.json`
  (de la API y del servicio de vídeo, que valida los mismos tokens). Para otros entornos usa user-secrets (los dos
  proyectos comparten el mismo almacén, `atilen-api`) o variables de entorno (`TT_JWT_KEY` llega a los dos
  contenedores):

```bash
dotnet user-secrets set "Jwt:Key" "una-clave-larga-y-aleatoria" --project src/Atilen.Api
```

- `ConnectionStrings:Default` (SQL Server) está vacía en `appsettings.json` a propósito: en desarrollo la dan
  `appsettings.Development.json` y `appsettings.FakeDatos.json`; en otros entornos, user-secrets o la variable `ConnectionStrings__Default`
  (p. ej. `Server=mi-servidor;Database=Atilen;User Id=atilen;Password=...;Encrypt=True`). La conexión
  reintenta ante errores transitorios y usa consultas divididas para las colecciones.
- `Jwt:*`: `ExpirationMinutes` (15, el token de acceso de las cuentas), `AdminExpirationMinutes` (720, el del
  administrador, que no renueva), `RefreshDays` (30, «Mantener la sesión iniciada»), `SessionHours` (12, sin marcarlo),
  `RefreshMaxDays` (90, tope de cualquier sesión), `RefreshGraceSeconds` (30, margen del token de renovación anterior)
  y `MaxSessionsPerUser` (10). Las sesiones están en la tabla `AuthSessions` con la huella (SHA-256) del token, nunca
  el token; lo cerrado o caducado hace más de una semana se borra al abrir otra.
- `Cors:AllowedOrigins` incluye el frontend de Vite (`http://localhost:5173`); admite credenciales para que la cookie
  de la sesión llegue a `/api/auth` desde otro puerto.
- `Email:*` (el correo: carpeta de pruebas o SMTP) y `DataProtection:KeysDirectory` (las claves que firman el enlace de
  la contraseña nueva): ver *Correo*.
- `WebPush:*`: las claves VAPID y el contacto (secretos: ver *Notificaciones push*), `TimeToLiveHours` (24) y
  `MaxAgeHours` (12). `AllowedHosts` (los servicios push admitidos) está en `PushOptions`: lo que se ponga en la
  configuración se añade a esa lista.
- `Registration:ClubInviteRequired` (true: beta cerrada, un club solo se da de alta con una invitación del
  administrador), `Crests:*` (carpetas de escudos y fotos; `ClubUploadsOnly`) e `InjuryDocuments:Directory` (pruebas e
  informes de las lesiones).
- `Licensing:Provider` (`mock` o `stripe`) y `Licensing:Stripe:*`: la clave secreta y la del webhook son secretos
  (user-secrets, o `TT_STRIPE_SECRET_KEY` y `TT_STRIPE_WEBHOOK_SECRET` de `.env.production`); las URL de vuelta las
  pone `compose.yaml` con `TT_PUBLIC_URL`. `Passes:*`: días para canjear, parte del club, moneda y, con sus valores en
  `PassOptions`, el mínimo para cobrar, el cobro automático, la demora de la pasarela de cobros simulada y si se puede
  vender con ella (`SimulatedPayments`, false en Production).
- `OfficialSheets:*` (asturfutbol.es: URL base, ritmo, códigos de sección, minutos reglamentarios), `Videos:*`
  (carpeta de trabajo, tamaño máximo, trozo, formatos, vida de los tickets), `Videos:Storage:R2:*` solo en el servicio
  de vídeo (cuenta, bucket y carpeta del entorno; la clave de R2, user-secrets o
  `TT_R2_ACCESS_KEY_ID`/`TT_R2_SECRET_ACCESS_KEY`, que `compose.yaml` pasa al contenedor de vídeo y a ningún otro) y, en el servicio de vídeo, `VideoProcessing:*` (CRF,
  preset, alto máximo, audio, umbral para dejar tal cual, intentos, rutas de ffmpeg y ffprobe) y `Analysis:*` (el
  reparto del análisis: activado, intentos, alquiler, enlace de descarga y huellas de las claves de los trabajadores);
  en el trabajador de análisis, `AnalysisWorker:*` (dirección de la app, clave, ruta de `uv`, carpeta del analizador,
  tramo de prueba): ver cada `appsettings.json`.

## Migraciones y tests

Hay dos contextos con sus migraciones: `AppDbContext` (la base de cada entorno) y `RealDataDbContext` (la de datos
reales). Al arrancar, la API aplica primero las de la base real y después las del entorno.

```bash
dotnet ef migrations add NombreDeLaMigracion --project src/Atilen.Infrastructure --startup-project src/Atilen.Api --context AppDbContext --output-dir Persistence/Migrations
dotnet ef migrations add NombreDeLaMigracion --project src/Atilen.Infrastructure --startup-project src/Atilen.Api --context RealDataDbContext --output-dir Persistence/RealDataMigrations
```

```bash
dotnet test                       # tests/Atilen.Domain.Tests y tests/Atilen.Application.Tests
```

GitHub Actions pasa los mismos tests en cada push y en cada pull request (`.github/workflows/tests.yml`: restaurar,
compilar en Release y `dotnet test`). Los tests de SQL Server se quedan omitidos allí, como en cualquier máquina sin
`TT_RUN_LOCAL_SQL_TESTS=1`; si algo falla, los resultados `.trx` quedan como artefacto de la ejecución.

(`dotnet-ef` está como herramienta local: `dotnet tool restore` si hace falta.) Con la API en ejecución desde Visual
Studio los DLL de su `bin` quedan bloqueados: los dos contextos tienen fábrica de diseño (`AppDbContextFactory`,
`RealDataDbContextFactory`), así que la migración se puede generar con
`--startup-project src/Atilen.Infrastructure` sin compilar la API ni parar el depurador (la cadena sale de
`ConnectionStrings__Default` / `ConnectionStrings__RealData` o, sin ellas, de las bases locales de desarrollo).

Las migraciones son de SQL Server (`InitialCreate` recrea todo el esquema desde cero). Para empezar de cero basta con
borrar la base de datos: al arrancar se vuelve a crear, migrar y sincronizar. Los tests del analizador de vídeo van
aparte, con Python: `uv run pytest` en `src/Atilen.Analisis`.

**Manual de uso en PDF.** `python scripts/manual-pdf/build.py` genera el PDF compacto del manual a partir de su
exportación HTML de Claude Docs (`scripts/manual-pdf/manual.html`, que hay que volver a exportar al cambiar el
documento): lo imprime Google Chrome sin ventana y lo deja en la carpeta que contiene el repositorio
(`Manual de uso de Atilen.pdf`). Admite otra entrada, otra salida y `--tamano` (9,5 pt por defecto).

## Errores: códigos y mensajes en base de datos

Ningún mensaje de error va escrito en el código. Cada excepción lleva un **código** (`ErrorCode`, `Domain/Common/Errors`,
convención `área.motivo`) y sus argumentos; `DomainException`, `NotFoundException`, `ConflictException`,
`ForbiddenException`, `UnauthenticatedException` e `InvalidCredentialsException` derivan de `CodedException`. El
texto sale de la tabla **`ErrorMessages`** (código, idioma, plantilla con `{0}`, `{1}`...), cuya semilla es el
catálogo embebido `ErrorCatalog` (hoy solo español): la configuración de EF la vuelca con `HasData`, así que cada
migración que cambie el catálogo lleva las filas y al crear la base de datos desde cero quedan insertadas.

`GlobalExceptionHandler` resuelve el mensaje con `IErrorMessageResolver` (tabla cacheada 10 minutos) en el idioma de
`Accept-Language` (`es-ES,es;q=0.9` → `es`); si no hay traducción usa el español y, si el código no estuviera en la
tabla, la plantilla embebida. La respuesta ProblemDetails incluye el código en `code`:

```json
{ "status": 422, "title": "Regla de negocio incumplida", "detail": "CD Llanes no es un equipo del CD Lealtad: la licencia del club solo cubre su primer equipo y sus filiales.", "code": "club.team_not_filial" }
```

Lo que rechaza el propio framework antes de llegar al endpoint sale igual, con título, detalle y código del catálogo
(`Hosting/FrameworkProblems.cs`): un parámetro que falta o no se puede leer (`request.missing_parameter`, con su
nombre), un cuerpo que no es JSON válido (`request.invalid_body`), una ruta que no existe (`request.not_found`), un
token caducado o de antes de cambiar la contraseña (`auth.session_expired`) o una escritura del administrador
(`auth.admin_read_only`).

Las reglas de FluentValidation usan `WithCatalogMessage(ErrorCode.X, args)` (código + argumentos + texto por defecto)
y las de contraseña/email de Identity se mapean a `identity.*`; en los errores de validación cada campo lleva el
mensaje ya traducido. Para añadir un idioma: filas nuevas en `ErrorCatalog` (o directamente en la tabla) con el mismo
código y `Language` = "en", y la cultura en `UseRequestLocalization` (Program.cs). El test `ErrorCatalogTests`
comprueba que todo `ErrorCode` tiene mensaje.

## Correo

Lo que la app manda por correo (el enlace para poner una contraseña nueva, el aviso de que ha cambiado y los cambios de
horario acordados, a la federación con copia a los dos clubes y con `Reply-To` a ellos) se
encola con `IEmailOutbox` (Application) y sale por detrás: quien lo pide no espera al servidor de correo. La cola
(`EmailOutbox`, `Infrastructure/Email`) es un canal en memoria de `Email:QueueCapacity` (500) correos; la vacía
`EmailOutboxWorker`, solo en la API, de uno en uno. Un fallo pasajero (el servidor no responde, un 4xx) se reintenta a
los 10 s, al minuto y a los 5 minutos; uno definitivo (dirección o remitente rechazados, usuario o contraseña del
servidor mal, un certificado que no vale) se descarta. El registro nunca guarda la dirección entera (`d***@ejemplo.com`)
ni el contenido, que lleva el token. Los textos están junto a cada función (`PasswordResetEmails`,
`AccountVerificationEmails`, `RescheduleEmails`), cada uno en texto y en HTML diciendo lo mismo.

**El diseño de los correos** es uno para todos: `Application/Common/Email/EmailLayout.cs` (`Page`, con `Paragraph`,
`Button`, `Note`, `Facts` y `LinkFallback`). Cabecera azul con el degradado de la web, el logotipo y el lema, una línea
dorada, el contenido sobre blanco (etiqueta, título y cuerpo) y el pie; tablas y estilos en línea (lo único que
respetan todos los programas, también Outlook, que se queda con el azul liso), botón «a prueba de balas», el texto de la
lista de correos (preheader) y, en el móvil, márgenes estrechos y el botón a todo el ancho. El logotipo
(`Infrastructure/Email/atilen-logo.png`, 112 × 112, recurso del ensamblado) va dentro de cada correo como imagen
relacionada (`cid:logo@atilen`, lo añade `EmailComposer`), así se ve aunque el programa bloquee las imágenes de fuera.
Cada correo sale con `Reply-To` a `Email:ReplyTo` (`soporte@atilen.com`) salvo que diga otro (el acuerdo de un cambio
de horario, a los clubes).

`Email:Provider` y `Email:OnlyTo` eligen cómo sale cada correo (`RoutingEmailSender`, con `EmailOptions.RouteFor`):

- **`folder`**: no sale del equipo. Cada correo queda como `.eml` en `Email:Folder`
  (`data/mail`, que no se versiona; la ruta completa sale en el log al arrancar) y se abre con cualquier programa de
  correo o con el Bloc de notas. En Docker es `mail/` del volumen de datos del entorno; desde Windows,
  `\\wsl.localhost\docker-desktop\mnt\docker-desktop-disk\data\docker\volumes\<volumen>\_data\mail` (`Start-Docker.ps1`
  la escribe al acabar).
- **`smtp`** (todos los entornos: es lo que trae `appsettings.json`): por el SMTP de Zoho Mail (`smtppro.zoho.eu`,
  465 con `SslOnConnect`; el centro de datos de la UE), con MailKit (licencia MIT) y siempre cifrado
  (`Email:Smtp:Security` = `StartTls`, 587, o `SslOnConnect`, 465; sin cifrar no arranca el envío). Sale de
  `no-responder@atilen.com` (`Email:From`), que tiene que ser un alias del buzón: Zoho solo deja mandar con la
  dirección del buzón o uno de sus alias. El buzón (la dirección completa) y una **contraseña específica de
  aplicación** (accounts.zoho.eu → Seguridad → Contraseñas específicas de la aplicación; nunca la del buzón) van en
  `TT_SMTP_USER` y `TT_SMTP_PASSWORD` del `.env` del entorno (los pasa `compose.yaml` a todos) o en los user-secrets
  (`Email:Smtp:UserName`, `Email:Smtp:Password`); nunca en el repositorio. Zoho limita los envíos a direcciones de
  fuera según la reputación de la cuenta (de 50 a 500 por hora): si se pasa, responde 5xx y ese correo se descarta.
  - **Pruebas** (Development y FakeDatos, `Email:OnlyTo = ["@atilen.com"]`): solo salen los correos a esas
    direcciones o dominios (los alias de atilen.com llegan al buzón; las cuentas inventadas de FakeDatos, que son
    `@datosfake.test`, nunca reciben nada); los demás quedan en la carpeta como con `folder`. Sin `TT_SMTP_USER`, todos
    a la carpeta: así se trabaja sin el buzón. Para probar con direcciones de fuera (un Gmail propio, para ver si llega
    a la bandeja o al spam), `TT_EMAIL_TEST_TO` en `.env.development` o `.env.fakedatos`, separadas por comas: la pasan
    `compose.development.yaml` y `compose.fakedatos.yaml` como `Email:OnlyTo:1` (en Visual Studio, el mismo ajuste en
    los user-secrets), así ninguna dirección personal va al repositorio.
  - **Todos** (Pilot y Production, `OnlyTo` vacía): salen todos. Sin el buzón no sale ninguno.

`Email:WebUrl` es la web a la que llevan los enlaces (en Docker la pone `compose.yaml` con `TT_PUBLIC_URL`) y
`Email:FromName`, el nombre del remitente («Atilen»). Si falta algo (la web, el servidor, el remitente o, fuera de
pruebas, el buzón), la API arranca igual, lo avisa en el log y no manda nada: `POST /api/auth/password/forgot` responde
503 `email.unavailable` y el alta sigue sin mandar el correo para verificar la cuenta (se pide después desde la cuenta).

**Probar el envío.** La pestaña «Correo» de la administración (`GET /api/admin/email`) dice cómo está en ese entorno
(`folder`, `test` o `live`, servidor, remitente, respuestas, la lista de pruebas, si el buzón está puesto y, si no puede
salir ninguno, por qué) y `POST /api/admin/email/test` (`SendTestEmailsCommand`, `EmailSamples`) manda en el momento,
sin la cola ni reintentos (`IEmailDelivery`), un ejemplo de cada correo (verificar la cuenta, contraseña nueva,
contraseña cambiada y cambio de horario a la federación) a la dirección que se elija, con «Prueba ·» en el asunto y
enlaces que no valen; de cada uno dice si el servidor lo aceptó, si se quedó en la carpeta (y por qué) o qué falló
(`EmailErrors`: remitente que no es un alias, usuario o contraseña que no valen, servidor que no responde, el límite de
envíos). Para probarlo en FakeDatos: el buzón y su contraseña de aplicación en `.env.fakedatos`, volver a arrancar la
API y mandar las pruebas a una dirección `@atilen.com` (o darse de alta con una y pedir «¿Has olvidado tu
contraseña?»).

**Verificar la cuenta.** Darse de alta no verifica: al terminar el alta (club, cuerpo técnico o jugador) se manda al
correo de la cuenta un enlace `{Email:WebUrl}/verificar-cuenta#token` y solo abrirlo la verifica, desde ese momento
(`VerifiedAt` en `Clubs`, `Coaches` o `Players`; `EmailConfirmed` en Identity). Es el token de confirmación de correo
de Identity con su propio proveedor (`VerificationLinkTokenProvider`, 7 días: `AccountVerificationPolicy.LinkLifetime`),
con la `SecurityStamp` dentro como el de la contraseña (deja de valer si cambia la contraseña) y sin nada guardado en
la base; abrirlo otra vez no cambia la fecha. Si no llegó o caducó, la cuenta pide otro (`POST /api/auth/verification`,
desde la banda de aviso o desde «Verifica tu cuenta» en sus ajustes) y el administrador se lo puede reenviar a un club; como mucho uno cada 2 minutos y 5 al día por cuenta. La insignia de
verificado sale con el nombre del club, del técnico o del jugador; en la ficha de un jugador del proveedor, si alguna
de sus fichas está vinculada a una cuenta verificada. La migración `AccountVerification` deja verificadas desde su alta
las cuentas inventadas de FakeDatos (`@datosfake.test`) y sin verificar las de verdad que hubiera, que lo piden desde
su cuenta.

**Contraseña olvidada.** El enlace lleva detrás de `#` (así el navegador no lo manda al servidor al abrir la página ni a
otras webs en el `Referer`) el id de la cuenta y el token de Identity (`DataProtectorTokenProvider`, 1 hora:
`PasswordPolicy.ResetLinkLifetime`), firmado y cifrado con Data Protection y con la `SecurityStamp` dentro: deja de
valer al usarlo o en cuanto cambia la contraseña, y no se guarda nada en la base. Las claves de Data Protection van en
`DataProtection:KeysDirectory` (en Docker, `/app/keys`, un volumen que solo monta la API: `TT_KEYS_VOLUME`, por defecto
el del entorno con `-keys` en vez de `-data`), para que reiniciar o reconstruir la API no deje sin valor los enlaces ya
mandados; en Windows, además, cifradas con DPAPI. En Docker van sin cifrar (.NET lo avisa en el log al arrancar): las
protege que solo la API monte el volumen y que solo pueda leerlo su usuario. Sin ese ajuste, donde las deja .NET (en
Visual Studio, el perfil del usuario de Windows). Límites: por IP, con el limitador de ASP.NET Core
(`PasswordResetRateLimits`: 5 peticiones del enlace cada 15 minutos y 20 comprobaciones o cambios), y por cuenta
(`PasswordResetLimiter`: un correo cada 2 minutos y 5 al día, sin que la respuesta cambie); los dos, en memoria: un
reinicio de la API los pone a cero. La cuenta del administrador no se recupera así.

## Notificaciones push

Los avisos de la campanita (`Alerts`) salen también como notificaciones Web Push (RFC 8030, cifradas según el RFC 8291 y
firmadas con VAPID, RFC 8292) en los navegadores donde la cuenta las ha activado. No cambia quién crea los avisos:
cualquier `Alert` nuevo sale también por aquí (convocatoria enviada o cambiada, no convocado, recordatorio del día antes,
entrenamientos, faltas, sanciones, pases, licencia...).

- **Suscripciones** (`PushDevices`, `Domain/Push`): la dirección del servicio push (`endpoint`, única y con
  intercalación binaria: un navegador recibe las de una sola cuenta, la última que las activa), las claves del navegador
  (`p256dh`, `auth`), un nombre («Chrome en Android») y la última entrega. Solo se admiten direcciones de
  `WebPush:AllowedHosts` (Google, Mozilla, Apple y Microsoft). Se borra la que el servicio da por muerta (404 o 410),
  salvo en sus dos primeros minutos (`PushDevice.IsNew`: la primera suscripción de un navegador tarda unos segundos en
  existir para su servicio, y mientras tanto cuenta como fallo pasajero), y la que falla 5 veces seguidas
  (`PushDevice.MaxFailures`). Quitarla (`/unsubscribe`, también al salir de la cuenta) y cambiarla (`/renew`, desde el
  service worker) van sin sesión, con su secreto `auth` como prueba. Lo que cada cuenta silencia está en
  `PushSettings`, y los tipos que puede elegir cada tipo de cuenta, con su texto, en `PushKinds`.
- **Envío** (`DispatchPushesCommand` y `PushDispatchWorker`, solo en la API): cada aviso sale una vez aunque haya varios
  procesos (`Alerts.PushedAt`, que el primero marca con un `UPDATE` atómico). Lo despierta un `SaveChangesInterceptor`
  en cuanto se guardan avisos nuevos y, si no, repasa cada 30 s, de 50 en 50. No sale lo ya visto o resuelto en la app,
  lo silenciado ni lo de más de `WebPush:MaxAgeHours` (12: con el proceso parado, al volver no llega todo de golpe). Un
  fallo pasajero (429, 5xx o sin respuesta) se repite al cabo de 1 s y de 5 s, también en la notificación de prueba; el
  servicio push guarda la notificación `WebPush:TimeToLiveHours` (24) si el dispositivo está apagado o sin red.
- **Contenido** (`PushContent`): título, texto y enlace del aviso, y una etiqueta (`tag`) con su clave sin la marca de
  tiempo, para que en el dispositivo una convocatoria cambiada sustituya a la anterior. Como se ve en la pantalla de
  bloqueo, la posible lesión (`InjuryProposal`) va sin el nombre del jugador y la falta a un entrenamiento
  (`TrainingAbsence`), sin el motivo.
- **Claves VAPID** (`WebPush:PublicKey` y `WebPush:PrivateKey`, P-256 en base64url) y `WebPush:Subject`, el contacto
  del servidor dentro de la firma (`mailto:` o `https:`; Safari no las acepta sin él). Nunca en el repositorio:
  `Start-Docker.ps1` genera un par la primera vez en el `.env` de desarrollo, piloto y datos falsos
  (`TT_VAPID_PUBLIC_KEY`, `TT_VAPID_PRIVATE_KEY`); en publicación van en `.env.production` (`.\scripts\New-VapidKeys.ps1`
  las enseña para copiarlas) y, para `dotnet run`, `.\scripts\New-VapidKeys.ps1 -UserSecrets` las guarda en los
  user-secrets sin enseñarlas. En Docker el contacto es `TT_PUBLIC_URL`; si no es `https:` (en local, `http://`), se
  avisa en el log y se manda sin contacto. Sin claves la API arranca igual: `GET /api/push/config` dice que no hay
  notificaciones y lo pendiente se da por enviado. Cambiar las claves deja sin valor las suscripciones: la web vuelve a
  suscribir a quien las tenga activadas la próxima vez que entre.
- Librería `Lib.Net.Http.WebPush` (licencia MIT). La migración `PushNotifications` crea `PushDevices` y `PushSettings`,
  añade `Alerts.PushedAt` (los avisos de antes quedan como enviados) y mete en `CookieDefinitions` el service worker y
  la suscripción.

## Límite de llamadas y bloqueos

`ClientThrottlingMiddleware` (`Atilen.Hosting`, en la API y en el servicio de vídeo) con `ClientThrottle`
(Infrastructure/Security) cuenta en memoria las llamadas a `/api` y `/media` por IP y por IP + endpoint (método +
patrón de ruta) en ventanas de `Throttling:WindowSeconds` (60 s; 300 llamadas por IP y 60 por endpoint). Al superar
`RequestsPerWindow` o `RequestsPerEndpointPerWindow` la IP queda bloqueada `BanMinutes[n]` minutos según su
reincidencia reciente (5 min, 30 min, 1 día) y, pasado el último escalón, el doble cada vez hasta `MaxBanMinutes`;
tras `StrikeMemoryHours` sin incidencias vuelve al primer escalón. Mientras dura el bloqueo responde **429** con
`Retry-After` y ProblemDetails (`throttle.too_many_requests` / `throttle.banned`). Las rutas de `ExemptRoutes` no
cuentan para el límite por endpoint (sí para el de la IP): en la API, escudos, fotos, recortes del análisis y las
huellas y el avance que la web consulta cada pocos segundos (`…/callup/stamp`, `…/reschedule/stamp`, `…/video-analysis/stamp`,
`…/videos/progress`, `…/box-office/stamp`) y los toques de la taquilla en directo (`…/box-office/entries` y
`/api/box-office/{token}/entries`, también la huella del enlace de la puerta); en el servicio de vídeo, los trozos de una subida, la reproducción y la descarga. La IP es la que
deja `UseForwardedHeaders` con
`ReverseProxy:ForwardLimit` proxies de confianza delante (1 con Nginx solo, 2 con un túnel o un Caddy delante).
Es por proceso: con varias instancias haría falta compartir los contadores (Redis).

## Decisiones y siguientes pasos sugeridos

- **Identidad separada del dominio**: Identity gestiona credenciales; `Player`, `Coach` y `Club` son los agregados de negocio.
- **El acceso del cuerpo técnico lo da el club**: solo un técnico con un nombramiento vigente escribe en una plantilla
  (el club la consulta), y nunca más allá de la temporada. Solo hay una cuenta por club y, mientras dure la beta
  cerrada, un club solo se da de alta con una invitación del administrador para ese club
  (`Registration:ClubInviteRequired`); sin ella, el primero que elige ese nombre se lo queda.
- **La plantilla es el límite de privacidad**: actas internas, estadísticas, lesiones y vídeos pertenecen a la `Squad`;
  nada sale de ella salvo con un pase de un partido, que dan el club o su primer entrenador (hacerla pública solo deja que
  otros lo pidan). Los códigos personales de las fichas los genera el cuerpo técnico vigente.
- **Roles del staff**: todos los miembros vigentes del cuerpo técnico registran actas y llevan la plantilla, pero
  abrirla hacia fuera (la visibilidad, dar y revocar pases) se reserva al primer entrenador y al club
  (`Squad.CanGrantAccess`). Si hiciera falta, el siguiente paso sería repartir por rol el resto (lesiones al fisio,
  vídeos al analista...).
- **Pagos y vídeo**: activar Stripe en las licencias (el código está, pero todos los entornos usan la pasarela
  simulada); una pasarela real para el cobro de los pases y los cobros de los clubes, en lugar de `FakePaymentGateway`
  y `SimulatedPayoutProvider`; el bucket de R2 de publicación (hoy solo el de pruebas, con una carpeta por entorno)
  y la retransmisión en directo.
- **Estadísticas**: importar las estadísticas oficiales por jugador que publica SportsPress en los eventos jugados.
  La comparativa en la liga (`GetLeagueComparisonQuery`) usa las mismas plantillas que las medias del panel del
  jugador: la suya y las abiertas a solicitudes, y de esas solo nombra a quien ha hecho público su perfil. Los pesos de la nota están en `PerformanceRating` y se pueden afinar
  con datos reales (por ejemplo, contrastándolos con las puntuaciones que publica la web en las convocatorias).
- **Sesiones**: token de acceso corto y renovación con una cookie HttpOnly de un solo uso (rotación con margen y
  detección de reutilización, `AuthSessions` en Infrastructure/Identity); la huella de la contraseña (`sst`) sigue
  cortando al momento los tokens de antes de cambiarla. La contraseña olvidada se recupera con un enlace al correo
  (*Correo*).
- **Infra**: eventos de dominio con outbox (ya hay punto de extensión en `AppDbContext.SaveChangesAsync`) y, con varias
  instancias, contadores del límite de llamadas compartidos (Redis).
