using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TercerTiempo.Infrastructure.FootballData;
using TercerTiempo.Infrastructure.FootballData.FutbolAsturiano;

namespace TercerTiempo.Application.Tests;

// futbolasturiano.es a veces lleva a una página de publicidad (una noticia u otro partido) con un 200 en lugar de lo
// pedido. El 30-11-2026 la lista de temporadas acabó en la página de «Hispano – La Fresneda CF» y la pasada falló con
// «'<' is an invalid start of a value»: ahora se vuelve a pedir y de esa otra página no se lee nada.
public class FutbolAsturianoWrongPageTests
{
    private const string Advert = "https://www.futbolasturiano.es/evento/hispano-la-fresneda-cf/";
    private const string Seasons = """[{"id":403,"name":"2026/2027"}]""";
    private const string Leagues = """[{"id":164,"name":"1ª AsturFútbol","slug":"1a-asturfutbol"}]""";

    [Fact]
    public async Task Data_that_ends_up_on_another_page_is_requested_again()
    {
        var site = new Site()
            .On("v2/sp_season?", Page(Advert, 15371), Json(Seasons))
            .On("v2/sp_league?", Json(Leagues));

        var competitions = await Provider(site).GetCompetitionsAsync(default);

        Assert.Equal("2026/2027", Assert.Single(competitions).SeasonLabel);
        Assert.Equal(2, site.Requests("v2/sp_season?"));
    }

    [Fact]
    public async Task Data_that_comes_as_a_web_page_without_a_redirect_is_requested_again()
    {
        var site = new Site()
            .On("v2/sp_season?", new Reply("<!DOCTYPE html><html><body>Publicidad</body></html>", "text/html"), Json(Seasons))
            .On("v2/sp_league?", Json(Leagues));

        await Provider(site).GetCompetitionsAsync(default);

        Assert.Equal(2, site.Requests("v2/sp_season?"));
    }

    [Fact]
    public async Task If_the_site_keeps_sending_to_another_page_the_run_stops_and_says_where_it_went()
    {
        var site = new Site().On("v2/sp_season?", Page(Advert, 15371));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Provider(site).GetCompetitionsAsync(default));

        Assert.Contains("mandó a otra página", error.Message);
        Assert.Contains(Advert, error.Message);
        Assert.Equal(3, site.Requests("v2/sp_season?"));
    }

    [Fact]
    public async Task A_match_page_that_turns_out_to_be_another_match_is_requested_again()
    {
        var site = new Site().On("/?p=15383",
            Page(Advert, 15371, referee: "Árbitro de otro partido"),
            Page("https://www.futbolasturiano.es/evento/cd-tuilla-cd-tineo/", 15383, referee: "Árbitro del partido"));

        var officials = await Provider(site).GetMatchOfficialsAsync("15383", default);

        Assert.Equal("Árbitro del partido", Assert.Single(officials!).Name);
        Assert.Equal(2, site.Requests("/?p=15383"));
    }

    [Fact]
    public async Task Nothing_is_read_from_another_match_page_even_if_the_right_one_never_comes()
    {
        var site = new Site().On("/?p=15383", Page(Advert, 15371, referee: "Árbitro de otro partido"));

        Assert.Null(await Provider(site).GetMatchOfficialsAsync("15383", default));
        Assert.Equal(3, site.Requests("/?p=15383"));
    }

    [Theory]
    [InlineData("""<body data-rsssl=1 class="wp-singular sp_event-template-default single single-sp_event postid-15383 sportspress">""", true)]
    [InlineData("""<BODY class='single postid-15383'>""", true)]
    [InlineData("""<body class="single postid-153830">""", false)]
    [InlineData("""<body class="home blog"><div class="postid-15383">""", false)]
    [InlineData("""<div class="postid-15383">""", false)]
    public void A_page_is_the_one_asked_for_only_if_its_body_says_so(string html, bool isThePost) =>
        Assert.Equal(isThePost, WordPressPage.IsPost(html, 15383));

    private static FutbolAsturianoFootballDataProvider Provider(Site site) => new(
        new HttpClient(site) { BaseAddress = new Uri("https://www.futbolasturiano.es/wp-json/") },
        Options.Create(new FootballDataOptions { FutbolAsturiano = new FutbolAsturianoOptions { RequestDelayMs = 0 } }),
        new NoWaitClock(),
        NullLogger<FutbolAsturianoFootballDataProvider>.Instance);

    private static Reply Json(string body) => new(body, "application/json");

    private static Reply Page(string landedAt, int postId, string? referee = null)
    {
        var officials = referee is null
            ? string.Empty
            : "<table class=\"sp-event-officials\"><thead><tr><th>Árbitro</th></tr></thead>"
              + $"<tbody><tr><td><a href=\"https://www.futbolasturiano.es/official/arbitro/\">{referee}</a></td></tr></tbody></table>";
        var html = "<!DOCTYPE html><html><head><title>futbolasturiano.es</title></head>"
            + $"<body data-rsssl=1 class=\"wp-singular single single-sp_event postid-{postId}\">{officials}</body></html>";
        return new Reply(html, "text/html", landedAt);
    }

    private sealed record Reply(string Body, string MediaType, string? LandedAt = null);

    // Cada dirección responde lo que se le dé, en orden, y repite la última. Una respuesta con LandedAt hace lo que
    // HttpClient al seguir una redirección: la petición se queda con la dirección a la que llegó.
    private sealed class Site : HttpMessageHandler
    {
        private readonly List<(string Url, Queue<Reply> Replies)> _routes = [];
        private readonly Dictionary<string, int> _requests = [];

        public Site On(string url, params Reply[] replies)
        {
            _routes.Add((url, new Queue<Reply>(replies)));
            return this;
        }

        public int Requests(string url) => _requests.GetValueOrDefault(url);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            var route = _routes.FirstOrDefault(r => url.Contains(r.Url, StringComparison.Ordinal));
            if (route.Replies is null)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });

            _requests[route.Url] = Requests(route.Url) + 1;
            var reply = route.Replies.Count > 1 ? route.Replies.Dequeue() : route.Replies.Peek();
            if (reply.LandedAt is not null) request.RequestUri = new Uri(reply.LandedAt);

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new StringContent(reply.Body, Encoding.UTF8, reply.MediaType),
            });
        }
    }

    // Los reintentos esperan 2 s y 4 s: aquí no se espera.
    private sealed class NoWaitClock : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}
