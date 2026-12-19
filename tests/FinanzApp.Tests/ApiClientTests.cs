using System.Net;
using System.Runtime.CompilerServices;
using FinanzApp.Shared.Contracts;
using System.Reflection;
using FinanzApp.Client.Services;

namespace FinanzApp.Tests;

/// <summary>
/// Der HTTP-Zugriff des Clients gegen einen Attrappen-Server.
/// </summary>
/// <remarks>
/// Anlass war ein echter Fehlgriff: ein Endpunkt, der <c>204 No Content</c> antwortet, wurde über
/// den Helfer gerufen, der die Antwort als JSON liest. Ein leerer Rumpf ohne <c>Content-Type</c>
/// ist kein JSON — der Aufruf flog dem Aufrufer um die Ohren, statt still zu gelingen. Für solche
/// Endpunkte gibt es <c>SendWithoutResultAsync</c>; diese Tests halten die Zuordnung fest.
/// </remarks>
public sealed class ApiClientTests
{
    /// <summary>Antwortet immer gleich und merkt sich, was ankam.</summary>
    private sealed class StubHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public HttpRequestMessage? Received { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Received = request;

            // Genau wie ASP.NET Core bei Results.NoContent(): leerer Rumpf, kein Content-Type.
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new ByteArrayContent([]),
            });
        }
    }

    private static (FinanzAppApi Api, StubHandler Handler) Build(
        HttpStatusCode status = HttpStatusCode.NoContent)
    {
        var handler = new StubHandler(status);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") };
        return (new FinanzAppApi(http), handler);
    }

    private sealed class JsonHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
            });
    }

    // ── Der Client sagt Bescheid, wenn er etwas geändert hat ──────────────────────────────

    /// <summary>Ein geglückter Schreibvorgang meldet sich — genau einmal.</summary>
    /// <remarks>
    /// <para>Daran hängt, ob die Zahlen in der Navigation stimmen. Sie wurden genau einmal
    /// geholt, beim Start der Anwendung; wer danach eine Rechnung zuordnete, sah daneben
    /// weiter den alten Stand, bis er die Seite neu lud.</para>
    /// <para>Die Meldung sitzt im Transport und nicht in den Seiten: Jede Änderung läuft
    /// durch dieselben drei Methoden. Eine Liste schreibender Seiten wäre beim nächsten neuen
    /// Schirm unvollständig, und zwar lautlos.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_geglueckter_Schreibvorgang_meldet_sich()
    {
        var (api, _) = Build();
        var meldungen = 0;
        api.Changed += () => meldungen++;

        await api.DeleteTransactionAsync(42);

        Assert.Equal(1, meldungen);
    }

    /// <summary>Ein Abruf meldet sich nicht.</summary>
    /// <remarks>
    /// Sonst löste jeder Abruf ein Nachholen aus, und das Nachholen ist selbst ein Abruf:
    /// eine Schleife, die nie zur Ruhe käme.
    /// </remarks>
    [Fact]
    public async Task Ein_Abruf_meldet_sich_nicht()
    {
        var http = new HttpClient(new JsonHandler("3"))
        {
            BaseAddress = new Uri("http://localhost/"),
        };
        var api = new FinanzAppApi(http);
        var meldungen = 0;
        api.Changed += () => meldungen++;

        await api.RemainingRecoveryCodesAsync();

        Assert.Equal(0, meldungen);
    }

    /// <summary>Ein abgelehnter Schreibvorgang meldet sich nicht.</summary>
    /// <remarks>
    /// Er hat nichts geändert. Ein Nachholen danach bestätigte bloß den alten Stand — und
    /// verbrauchte dafür die teuerste Abfrage der Anwendung.
    /// </remarks>
    [Fact]
    public async Task Ein_abgelehnter_Schreibvorgang_meldet_sich_nicht()
    {
        var (api, _) = Build(HttpStatusCode.BadRequest);
        var meldungen = 0;
        api.Changed += () => meldungen++;

        await Assert.ThrowsAsync<ApiException>(() => api.DeleteTransactionAsync(42));

        Assert.Equal(0, meldungen);
    }

    [Fact]
    public async Task Eine_Buchung_loeschen_vertraegt_die_leere_Antwort()
    {
        var (api, handler) = Build();

        await api.DeleteTransactionAsync(42);

        Assert.Equal(HttpMethod.Delete, handler.Received!.Method);
        Assert.Equal("/api/transactions/42", handler.Received.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Passwort_aendern_vertraegt_die_leere_Antwort()
    {
        var (api, handler) = Build();

        await api.ChangePasswordAsync("Demo-Haushalt-2026!", "Neues-Passwort-2026!");

        Assert.Equal(HttpMethod.Post, handler.Received!.Method);
        Assert.Equal("/api/auth/password", handler.Received.RequestUri!.AbsolutePath);
    }

    /// <summary>
    /// <b>Jede</b> Methode ohne Ergebnis verträgt die leere Antwort.
    /// </summary>
    /// <remarks>
    /// <para>Die beiden Prüfungen darüber stehen je für eine Methode. Genau daran ist diese
    /// Zuordnung ein zweites Mal gerissen: Eine neu dazugekommene Methode rief den falschen
    /// Helfer, und niemand trug hier eine dritte Prüfung nach. Der Server nahm den Wert weg,
    /// die Anzeige meldete einen Fehlschlag — und das ist schlimmer als ein Fehler, weil sie
    /// das Gegenteil von dem sagt, was geschehen ist.</para>
    /// <para>Darum hier nicht noch eine Zeile, sondern die Form: Wer kein Ergebnis
    /// zurückgibt, ruft einen Endpunkt ohne Rumpf und muss das aushalten. Das gilt für jede
    /// Methode, die es heute gibt, und für jede, die noch kommt.</para>
    /// <para>Was das <i>nicht</i> fängt: eine Methode <i>mit</i> Ergebnis an einem Endpunkt,
    /// der 204 antwortet. Die Form sagt dort nichts, weil die Rückgabe wie ein voller Rumpf
    /// aussieht.</para>
    /// </remarks>
    [Fact]
    public async Task Keine_Methode_ohne_Ergebnis_stolpert_ueber_die_leere_Antwort()
    {
        var (api, _) = Build();
        var klagen = new List<string>();
        var geprueft = 0;

        foreach (var methode in OhneErgebnis())
        {
            object?[] gaben;

            try
            {
                gaben = [.. methode.GetParameters().Select(p => Wert(p.ParameterType, api))];
            }
            catch (NotSupportedException)
            {
                // Ein Übergabewert, den dieses Gerüst nicht bauen kann. Lieber auffallen als
                // schweigend überspringen: eine Prüfung, die leise weniger prüft, ist die
                // gefährlichste Art von grün.
                klagen.Add($"{methode.Name}: Übergabewerte nicht baubar");
                continue;
            }

            geprueft++;

            try
            {
                await (Task)methode.Invoke(methode.IsStatic ? null : api, gaben)!;
            }
            catch (TargetInvocationException ausgepackt)
            {
                klagen.Add($"{methode.Name}: {ausgepackt.InnerException?.Message}");
            }
            catch (ApiException fehler)
            {
                klagen.Add($"{methode.Name}: {fehler.Message}");
            }
        }

        Assert.True(geprueft > 20, $"Nur {geprueft} Methoden gefunden — die Suche greift nicht.");
        Assert.Empty(klagen);
    }

    /// <summary>Alle Methoden am Client, die kein Ergebnis zurückgeben.</summary>
    private static IEnumerable<MethodInfo> OhneErgebnis()
    {
        var eigene = typeof(FinanzAppApi).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.ReturnType == typeof(Task));

        var angehaengte = typeof(FinanzAppApi).Assembly.GetTypes()
            .Where(t => t.IsSealed && t.IsAbstract && t.Namespace?.Contains("Services") == true)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.ReturnType == typeof(Task)
                        && m.GetParameters() is [{ ParameterType: var erster }, ..]
                        && erster == typeof(FinanzAppApi));

        return eigene.Concat(angehaengte).Where(m => !m.IsGenericMethodDefinition);
    }

    /// <summary>Ein harmloser Wert je Übergabe — der Attrappen-Server sieht ihn ohnehin nur an.</summary>
    private static object? Wert(Type art, FinanzAppApi api)
    {
        if (art == typeof(FinanzAppApi)) { return api; }
        if (art == typeof(CancellationToken)) { return CancellationToken.None; }
        if (art == typeof(string)) { return "x"; }
        if (art.IsEnum) { return Enum.GetValues(art).GetValue(0); }
        if (art.IsArray) { return Array.CreateInstance(art.GetElementType()!, 0); }

        if (Nullable.GetUnderlyingType(art) is not null)
        {
            return null;
        }

        if (art.IsValueType)
        {
            return Activator.CreateInstance(art);
        }

        if (art.IsInterface || art.IsAbstract)
        {
            throw new NotSupportedException(art.Name);
        }

        // Rümpfe sind Records mit Pflichtfeldern. Uninitialisiert reicht: Hier wird nur
        // verschickt, und was auf dem Draht steht, prüfen andere Tests.
        return RuntimeHelpers.GetUninitializedObject(art);
    }

    [Fact]
    public async Task Ein_Fehler_kommt_als_ApiException_und_nicht_roh()
    {
        var (api, _) = Build(HttpStatusCode.BadRequest);

        // Die Oberfläche fängt ApiException und stellt die Meldung ans Feld. Fliegt etwas anderes,
        // fängt sie es nicht — und die Seite bleibt mit einem Fehlerbalken stehen.
        await Assert.ThrowsAsync<ApiException>(
            () => api.ChangePasswordAsync("alt-alt-alt-1!", "neu-neu-neu-2!"));
    }

    // ── Was der Server sagt, und was der Client daraus macht ───────────────────────────────

    /// <summary>
    /// Kein Depot im Haushalt ist kein Fehler.
    /// </summary>
    /// <remarks>
    /// Der Endpunkt antwortet mit 404. Gelesen wurde das über <c>GetFromJsonAsync</c>, und das
    /// wirft bei jedem Status außerhalb von 2xx — die Seite meldete daraufhin „Keine Verbindung
    /// zum Server“, obwohl der Server sauber geantwortet hatte.
    /// </remarks>
    [Fact]
    public async Task Ohne_Depot_kommt_null_und_keine_Ausnahme()
    {
        var (api, handler) = Build(HttpStatusCode.NotFound);

        Assert.Null(await api.GetPortfolioAsync());
        Assert.Equal("/api/portfolio", handler.Received!.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Ohne_Darlehen_kommt_null_und_keine_Ausnahme()
    {
        var (api, _) = Build(HttpStatusCode.NotFound);

        Assert.Null(await api.GetPrimaryLoanAsync());
    }

    /// <summary>
    /// Ein Serverfehler bleibt ein Fehler und nennt sich nicht „kein Depot“.
    /// </summary>
    /// <remarks>
    /// Nur die 404 heißt „gibt es nicht“. Fing der Aufruf jede Ausnahme ab, sähe ein Ausfall
    /// aus wie ein leerer Bestand — und der Bereich schwiege über einen Ausfall.
    /// </remarks>
    [Fact]
    public async Task Ein_Serverfehler_wird_nicht_zu_einem_leeren_Depot()
    {
        var (api, _) = Build(HttpStatusCode.InternalServerError);

        await Assert.ThrowsAsync<ApiException>(() => api.GetPortfolioAsync());
        await Assert.ThrowsAsync<ApiException>(() => api.GetPortfolioGainAsync());
    }

    /// <summary>
    /// Eine abgelehnte Anfrage ist keine fehlende Verbindung.
    /// </summary>
    /// <remarks>
    /// „Keine Verbindung zum Server“ behauptet eine Ursache. Hat der Server geantwortet, ist
    /// sie widerlegt — und der Benutzer sucht den Fehler an der falschen Stelle.
    /// </remarks>
    [Fact]
    public async Task Ein_abgelehnter_Zugriff_meldet_nicht_die_Verbindung()
    {
        var (api, _) = Build(HttpStatusCode.Forbidden);

        var fehler = await Assert.ThrowsAsync<ApiException>(() => api.GetPortfolioAsync());

        Assert.DoesNotContain("Verbindung", fehler.Message);
        Assert.Contains("Rechte", fehler.Message);
    }

    // ── Pfade, die an zwei Orten stehen ────────────────────────────────────────────

    /// <summary>
    /// Client und Server meinen bei den Kennzahlen denselben Pfad.
    /// </summary>
    /// <remarks>
    /// <para>Ein Pfad ist eine Zeichenkette an zwei Orten, und kein Übersetzer prüft, ob sie
    /// gleich sind. Beim Umbenennen von <c>/api/overview/more</c> auf <c>/api/overview</c> hätte
    /// ein vergessenes Ende nichts zum Einsturz gebracht: Das Gerippe baut, die Tests laufen,
    /// und erst die Navigation bleibt im Betrieb ohne Zahlen stehen — still, denn der Aufruf
    /// scheitert dort mit Absicht lautlos.</para>
    /// <para>Darum steht der Pfad hier einmal, und beide Enden werden an ihm gemessen.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Kennzahlen_laufen_auf_beiden_Seiten_ueber_denselben_Pfad()
    {
        const string pfad = "/api/overview";

        var (api, handler) = Build();

        // Der leere Rumpf ist hier nicht die Sache — gemessen wird, wohin der Aufruf geht.
        await Assert.ThrowsAsync<ApiException>(() => api.GetAppOverviewAsync());

        Assert.Equal(pfad, handler.Received!.RequestUri!.AbsolutePath);

        var endpunkte = File.ReadAllText(
            Path.Combine(Quellwurzel(), "Endpoints", "ApiEndpoints.cs"));

        // Die Gruppe trägt das Präfix "/api"; abgebildet wird der Rest.
        Assert.Contains($"MapGet(\"{pfad["/api".Length..]}\"", endpunkte);
    }

    // ── Handreichungen ────────────────────────────────────────────────────────

    /// <summary>
    /// Der Ordner <c>src/FinanzApp.Api</c>, von dieser Prüfdatei aus gesucht.
    /// </summary>
    /// <remarks>
    /// Gesucht wird vom Pfad <em>dieser Datei</em> aus und nicht vom Ausgabeordner: Der liegt
    /// bei einem Lauf neben der laufenden Anwendung irgendwo im Zwischenspeicher, und von dort
    /// führt kein Weg zurück zum Quelltext.
    /// </remarks>
    private static string Quellwurzel([CallerFilePath] string hier = "")
    {
        var ordner = new DirectoryInfo(Path.GetDirectoryName(hier) ?? AppContext.BaseDirectory);

        while (ordner is not null)
        {
            var kandidat = Path.Combine(ordner.FullName, "src", "FinanzApp.Api");

            if (Directory.Exists(kandidat))
            {
                return kandidat;
            }

            ordner = ordner.Parent;
        }

        throw new DirectoryNotFoundException(
            $"src/FinanzApp.Api nicht gefunden — gesucht ab {hier} aufwärts.");
    }
}
