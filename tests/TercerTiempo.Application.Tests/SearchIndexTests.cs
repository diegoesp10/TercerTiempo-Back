using TercerTiempo.Application.Search;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;

namespace TercerTiempo.Application.Tests;

public class SearchIndexTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);

    private static readonly Guid League = Guid.NewGuid();
    private static readonly Guid Vallobin = Guid.NewGuid();
    private static readonly Guid Roces = Guid.NewGuid();
    private static readonly Guid Nalon = Guid.NewGuid();
    private static readonly Guid Caudal = Guid.NewGuid();
    private static readonly Guid CaudalB = Guid.NewGuid();
    private static readonly Guid PepeEntry = Guid.NewGuid();
    private static readonly Guid NalonRoces = Guid.NewGuid();
    private static readonly Guid RocesSquad = Guid.NewGuid();
    private static readonly Guid PepeInSquad = Guid.NewGuid();
    private static readonly Guid ManualPlayer = Guid.NewGuid();

    private static SearchIndex Index() => SearchIndex.Build(new SearchCorpus(
        [new CorpusCompetition(League, "1ª AsturFútbol", "Primera", null, "Asturias", 5, 5, Guid.NewGuid(), "2026/2027", 20, 38, 60)],
        [
            new CorpusTeam(Vallobin, "CD Vallobín", "VAL", "/crest/v", League, 4, 10),
            new CorpusTeam(Roces, "TSK Roces", "ROC", "/crest/r", League, 2, 13),
            new CorpusTeam(Nalon, "Nalón CF", "NAL", null, League, 9, 7),
            new CorpusTeam(Caudal, "Caudal Deportivo", "CAU", null, null, null, null),
            new CorpusTeam(CaudalB, "Caudal Deportivo 'B'", "CAU", null, null, null, null),
        ],
        [new CorpusClub(Guid.NewGuid(), "TSK Roces", [Roces], RocesVerifiedAt), new CorpusClub(Guid.NewGuid(), "Nalón CF", [Nalon])],
        [
            new CorpusPlayer(PepeEntry, Roces, "José Fernández Álvarez", Position.Forward, null),
            new CorpusPlayer(Guid.NewGuid(), Vallobin, "Pedro García", Position.Goalkeeper, null),
        ],
        [new CorpusMatch(NalonRoces, League, 6, Nalon, Roces, Now.AddDays(-7), MatchStatus.Played, 0, 1)],
        [new CorpusSquad(RocesSquad, Roces, "2026/2027", [
            new CorpusSquadPlayer(PepeInSquad, "José Fernández Álvarez", Position.Forward, 10, PepeEntry, null),
            new CorpusSquadPlayer(ManualPlayer, "Marcos Juvenil Prueba", Position.Defender, 22, null, null),
        ])],
        [new CorpusReferee(Sara, "Sara Ovies García", 7)],
        [
            new CorpusCoach(Xurde, "Xurde Menéndez Cueto", "/coach/x", [new CorpusCoachTeam(Vallobin, StaffRole.HeadCoach, true, new DateOnly(2027, 6, 30))]),
            new CorpusCoach(Laura, "Laura Prieto Suárez", null, [new CorpusCoachTeam(Roces, StaffRole.AssistantCoach, true, new DateOnly(2027, 6, 30))]),
            new CorpusCoach(Inigo, "Íñigo Antuña Rato", null, [
                new CorpusCoachTeam(Caudal, StaffRole.AssistantCoach, false, new DateOnly(2024, 6, 30)),
                new CorpusCoachTeam(Nalon, StaffRole.HeadCoach, false, new DateOnly(2026, 6, 30)),
            ]),
        ]), Now);

    private static readonly DateTimeOffset RocesVerifiedAt = new(2026, 3, 14, 9, 30, 0, TimeSpan.Zero);
    private static readonly Guid Sara = Guid.NewGuid();
    private static readonly Guid Xurde = Guid.NewGuid();
    private static readonly Guid Laura = Guid.NewGuid();
    private static readonly Guid Inigo = Guid.NewGuid();

    [Fact]
    public void A_verified_club_and_its_teams_carry_the_date_and_an_unverified_one_only_the_label()
    {
        var hits = Index().Search("roces", Stranger, null).Hits;
        var club = Assert.Single(hits, h => h.Doc.Type == SearchTypes.Club);
        var team = Assert.Single(hits, h => h.Doc.Type == SearchTypes.Team);
        Assert.Equal((RocesVerifiedAt, RocesVerifiedAt), (club.Doc.VerifiedAt, team.Doc.VerifiedAt));
        Assert.DoesNotContain("Club en Tercer Tiempo", team.Badges);

        var nalon = Assert.Single(Index().Search("nalon", Stranger, SearchTypes.Team).Hits);
        Assert.Null(nalon.Doc.VerifiedAt);
        Assert.Contains("Club en Tercer Tiempo", nalon.Badges);
        Assert.Null(Assert.Single(Index().Search("caudal deportivo b", Stranger, SearchTypes.Team).Hits).Doc.VerifiedAt);
    }

    [Fact]
    public void Coaches_are_found_by_name_with_their_role_and_current_team()
    {
        var hit = Assert.Single(Index().Search("menendez", Stranger, null).Hits);
        Assert.Equal((SearchTypes.Coach, $"/tecnicos/{Xurde}", "Entrenador de CD Vallobín"), (hit.Doc.Type, hit.Link, hit.Doc.Subtitle));
        Assert.Equal(("photo", "/coach/x", "/crest/v"), (hit.Doc.ImageKind, hit.Doc.ImageUrl, hit.Doc.SecondaryImageUrl));
    }

    [Fact]
    public void The_staff_of_a_team_is_found_by_the_team_and_marked_as_yours()
    {
        var hit = Assert.Single(Index().Search("roces", RocesStaff, SearchTypes.Coach).Hits);
        Assert.Equal((Laura, "Segundo entrenador de TSK Roces"), (hit.Doc.Id, hit.Doc.Subtitle));
        Assert.Contains("De tu equipo", hit.Badges);
        Assert.DoesNotContain("De tu equipo", Index().Search("roces", Stranger, SearchTypes.Coach).Hits[0].Badges);
    }

    [Fact]
    public void A_coach_without_a_team_now_shows_the_last_one_he_had()
    {
        var hit = Assert.Single(Index().Search("antuna", Stranger, null).Hits);
        Assert.Equal("Antes: Entrenador de Nalón CF", hit.Doc.Subtitle);
        // Los equipos de antes también lo encuentran.
        Assert.Contains(Index().Search("caudal", Stranger, SearchTypes.Coach).Hits, h => h.Doc.Id == Inigo);
    }

    [Fact]
    public void Referees_show_up_for_anyone_who_searches()
    {
        var hit = Assert.Single(Index().Search("ovies", Stranger, null).Hits);
        Assert.Equal((Sara, SearchTypes.Referee, $"/arbitros/{Sara}"), (hit.Doc.Id, hit.Doc.Type, hit.Link));
    }

    private static readonly SearchViewer Stranger = new(new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
    private static readonly SearchViewer RocesStaff = new(new HashSet<Guid> { Roces }, new HashSet<Guid> { RocesSquad }, new HashSet<Guid>());

    [Theory]
    [InlineData("vallobin")]
    [InlineData("VALLOBÍN")]
    [InlineData("valobin")]
    [InlineData("vallo")]
    public void Teams_are_found_without_accents_by_prefix_and_with_typos(string query)
    {
        var first = Index().Search(query, Stranger, null).Hits[0];
        Assert.Equal((SearchTypes.Team, Vallobin, $"/equipos/{Vallobin}"), (first.Doc.Type, first.Doc.Id, first.Link));
    }

    [Fact]
    public void Every_word_has_to_match_and_generic_club_initials_do_not_count()
    {
        var hits = Index().Search("caudal b", Stranger, null).Hits;
        Assert.Equal(CaudalB, hits[0].Doc.Id);

        Assert.Equal(Vallobin, Index().Search("cd vallobin", Stranger, null).Hits[0].Doc.Id);
        // Ningún equipo tiene dos de esas tres palabras: ni siquiera hay coincidencias parciales.
        Assert.Empty(Index().Search("vallobin roces caudal", Stranger, SearchTypes.Team).Hits);
    }

    [Fact]
    public void A_match_needs_both_teams_in_the_query()
    {
        var hit = Assert.Single(Index().Search("nalon roces", Stranger, SearchTypes.Match).Hits);
        Assert.Equal(($"/partidos/{NalonRoces}", "0-1"), (hit.Link, hit.Doc.Meta));
        Assert.Empty(Index().Search("roces", Stranger, SearchTypes.Match).Hits);
    }

    [Fact]
    public void Players_are_found_by_any_name_and_lead_to_their_team()
    {
        var hit = Index().Search("alvarez roces", Stranger, null).Hits[0];
        Assert.Equal((SearchTypes.Player, $"/equipos/{Roces}/jugadores/{PepeEntry}"), (hit.Doc.Type, hit.Link));
        Assert.Contains("TSK Roces", hit.Doc.Subtitle);

        // La ficha publicada no lleva dorsal (cambia de un partido a otro): ni se enseña ni sirve para buscar, así que
        // con un número solo queda la coincidencia parcial por el apellido.
        Assert.DoesNotContain("Dorsal", hit.Doc.Subtitle);
        Assert.True(Index().Search("alvarez 10", Stranger, null).Partial);
    }

    [Fact]
    public void A_player_added_by_the_staff_is_also_found_by_the_shirt_number_they_gave_him()
    {
        var hit = Index().Search("juvenil 22", RocesStaff, null).Hits[0];
        Assert.Equal(ManualPlayer, hit.Doc.Id);
        Assert.Contains("Dorsal 22", hit.Doc.Subtitle);
    }

    [Fact]
    public void Internal_squads_and_their_players_are_only_for_who_can_see_them()
    {
        Assert.DoesNotContain(Index().Search("marcos juvenil", Stranger, null).Hits, h => h.Doc.Id == ManualPlayer);
        Assert.DoesNotContain(Index().Search("roces", Stranger, null).Hits, h => h.Doc.Type == SearchTypes.Squad);

        var mine = Index().Search("marcos juvenil", RocesStaff, null).Hits[0];
        Assert.Equal($"/plantillas/{RocesSquad}/jugadores/{ManualPlayer}", mine.Link);

        // La ficha publicada de un jugador de tu plantilla lleva a su perfil interno.
        var pepe = Index().Search("jose fernandez", RocesStaff, null).Hits[0];
        Assert.Equal($"/plantillas/{RocesSquad}/jugadores/{PepeInSquad}", pepe.Link);
        Assert.Contains("Tu plantilla", pepe.Badges);

        // Un club ve las plantillas de todos sus equipos.
        var club = new SearchViewer(new HashSet<Guid> { Roces }, new HashSet<Guid>(), new HashSet<Guid> { Roces });
        Assert.Contains(Index().Search("roces", club, null).Hits, h => h.Doc.Type == SearchTypes.Squad);
    }

    [Fact]
    public void Your_own_teams_come_first()
    {
        var hits = Index().Search("roces", RocesStaff, SearchTypes.Team).Hits;
        Assert.Equal(Roces, hits[0].Doc.Id);
        Assert.Contains("Tu equipo", hits[0].Badges);
    }

    [Theory]
    [InlineData("asturfutbol")]
    [InlineData("primera asturfutbol")]
    [InlineData("1a asturfutbol")]
    public void Leagues_are_found_by_their_name_with_the_category_in_letters_or_numbers(string query)
    {
        var hit = Index().Search(query, Stranger, null).Hits[0];
        Assert.Equal((SearchTypes.Competition, $"/liga?competition={League}"), (hit.Doc.Type, hit.Link));
    }

    [Fact]
    public void A_team_name_with_two_words_is_not_read_as_a_match()
    {
        // «tsk roces» nombra a un solo equipo aunque el rival se llame parecido; una letra suelta tampoco nombra a nadie.
        Assert.Empty(Index().Search("tsk roces", Stranger, SearchTypes.Match).Hits);
        Assert.Empty(Index().Search("nalon c", Stranger, SearchTypes.Match).Hits);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    public void Too_short_queries_return_nothing(string query) => Assert.Empty(Index().Search(query, Stranger, null).Hits);

    [Theory]
    [InlineData("vallobin", "valobin", 1)]
    [InlineData("fernandez", "frenandez", 1)]
    [InlineData("roces", "rocas", 1)]
    [InlineData("abc", "xyz", 3)]
    public void Edit_distance_counts_transpositions_as_one(string a, string b, int expected) =>
        Assert.Equal(expected, SearchText.Distance(a, b, 3));
}
