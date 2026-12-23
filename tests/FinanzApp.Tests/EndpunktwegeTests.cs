using System.Text.RegularExpressions;
using FinanzApp.Api.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace FinanzApp.Tests;

/// <summary>
/// Jeder Aufruf des Clients trifft einen Endpunkt — mit demselben Verb.
/// </summary>
/// <remarks>
/// <para>Anlass war ein Endpunkt, der eingecheckt war und nie antwortete. Er stand in einer
/// Gruppe mit eigenem Präfix, und der Pfad, den ich daneben in den Client schrieb, setzte
/// dieses Präfix nicht davor. Der Server antwortete mit der Startseite statt mit Daten — der
/// Rückfall für alles, was keine API-Route trifft. Es gab keinen Fehler, nirgends: nicht beim
/// Bauen, nicht beim Start, nicht im Protokoll.</para>
/// <para>Ein Pfad ist eine Zeichenkette. Eine falsche übersetzt genauso fehlerfrei wie eine
/// richtige, und erst der Aufruf zeigt es — wenn ihn jemand macht. Darum hier: beide Seiten
/// nebeneinander, Zeile für Zeile.</para>
/// <para>Das Verb gehört dazu. Ohne es ginge ein GET auf einen Weg durch, an dem nur ein POST
/// hängt — der Weg stünde ja in der Liste. Das ist keine Theorie: Beim Eichen dieser Prüfung
/// blieb genau dieser Fall grün, solange nur Pfade verglichen wurden.</para>
/// </remarks>
public sealed class EndpunktwegeTests
{
    /// <summary>
    /// Beantwortet jede Frage nach einem Dienst mit ja.
    /// </summary>
    /// <remarks>
    /// Beim Anmelden leitet die Minimal-API her, woher jeder Parameter kommt — aus dem Rumpf,
    /// aus dem Weg oder aus den Diensten. Kennt sie einen Typ nicht, bricht sie ab. Hier wird
    /// kein Endpunkt gerufen, nur sein Weg gelesen; woher ein Parameter käme, ist dafür ohne
    /// Belang. Die Alternative wäre, die halbe Anwendung samt Datenbank hochzufahren, um eine
    /// Liste von Zeichenketten zu bekommen.
    /// </remarks>
    private sealed class AllesIstEinDienst : IServiceProviderIsService
    {
        public bool IsService(Type serviceType) => true;
    }

    /// <summary>
    /// Schiebt <see cref="AllesIstEinDienst"/> vor den eingebauten.
    /// </summary>
    /// <remarks>
    /// Eine eigene Anmeldung reicht nicht: Der Behälter trägt seine eigene Auskunft zuletzt
    /// nach und gewinnt damit. Also wird davor abgefangen statt dahinter angemeldet.
    /// </remarks>
    private sealed class MitEigenerAuskunft(IServiceProvider innen) : IServiceProvider
    {
        public object? GetService(Type serviceType)
            => serviceType == typeof(IServiceProviderIsService)
                ? new AllesIstEinDienst()
                : innen.GetService(serviceType);
    }

    /// <summary>Nimmt Endpunkte entgegen, ohne eine Anwendung zu sein.</summary>
    private sealed class Wegesammler(IServiceProvider dienste) : IEndpointRouteBuilder
    {
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();

        public IServiceProvider ServiceProvider { get; } = dienste;

        public IApplicationBuilder CreateApplicationBuilder()
            => new ApplicationBuilder(ServiceProvider);
    }

    private readonly record struct Aufruf(string Verb, string Weg)
    {
        public override string ToString() => $"{Verb} {Weg}";
    }

    /// <summary>Die Anmeldungen, die <c>Program.cs</c> vornimmt.</summary>
    /// <remarks>
    /// Die Liste und die Aufrufe darunter hängen aneinander: Ein Name ohne Zweig bricht
    /// <see cref="Anmelden"/>, ein Zweig ohne Namen wird nie durchlaufen, und ein Name, den
    /// <c>Program.cs</c> nicht kennt — oder umgekehrt — bricht
    /// <see cref="Die_Liste_der_Anmeldungen_ist_vollstaendig"/>.
    /// </remarks>
    private static readonly string[] Anmeldungen =
        ["MapAuth", "MapApi", "MapExtensions", "MapMailbox", "MapAiSettings"];

    private static void Anmelden(IEndpointRouteBuilder sammler, string name)
    {
        switch (name)
        {
            case "MapAuth": sammler.MapAuth(); break;
            case "MapApi": sammler.MapApi(); break;
            case "MapExtensions": sammler.MapExtensions(); break;
            case "MapMailbox": sammler.MapMailbox(); break;
            case "MapAiSettings": sammler.MapAiSettings(); break;
            default: throw new InvalidOperationException($"Keine Anmeldung für {name}.");
        }
    }

    /// <summary>
    /// Die Liste oben nennt genau die Anmeldungen, die <c>Program.cs</c> vornimmt.
    /// </summary>
    /// <remarks>
    /// Eine von Hand gepflegte Liste neben einer gepflegten Wirklichkeit läuft auseinander,
    /// und zwar lautlos: Die Prüfung bliebe grün und sähe nur die Hälfte. Am 23.12.2026 kam
    /// eine Gruppe dazu — bemerkt wurde es nur, weil zufällig im selben Zug ein Clientaufruf
    /// darauf zeigte. Ohne den wäre eine ganze Gruppe ungeprüft geblieben.
    /// </remarks>
    [Fact]
    public void Die_Liste_der_Anmeldungen_ist_vollstaendig()
    {
        var quelle = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Dienste", "Program.cs"));

        var inProgramm = Regex.Matches(quelle, @"(?m)^app\.(Map[A-Z]\w*)\(\);")
            .Select(t => t.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        Assert.True(
            inProgramm.Count > 3,
            $"Nur {inProgramm.Count} Anmeldungen in Program.cs gefunden — die Auslese greift "
            + "nicht mehr.");

        Assert.Equal(inProgramm.Order(StringComparer.Ordinal), Anmeldungen.Order(StringComparer.Ordinal));
    }

    /// <summary>Die Wege, die der Server wirklich anmeldet, je Verb.</summary>
    private static IReadOnlySet<Aufruf> Serverwege()
    {
        var dienste = new ServiceCollection()
            .AddRouting()
            .AddLogging()
            .AddAuthorization()
            .BuildServiceProvider();

        var sammler = new Wegesammler(new MitEigenerAuskunft(dienste));

        // Dieselben Anmeldungen wie in Program.cs. Fehlte eine, sähe diese Prüfung deren
        // Endpunkte nicht und meldete die Aufrufe des Clients fälschlich als tot.
        //
        // Dass die Liste vollständig ist, hält keine Erinnerung fest, sondern
        // <see cref="Die_Liste_der_Anmeldungen_ist_vollstaendig"/>: Am 23.12.2026 kam eine
        // Gruppe dazu, die Liste blieb stehen, und die Prüfung meldete zwei frische
        // Endpunkte als tot — richtig rot, aber aus dem falschen Grund.
        foreach (var name in Anmeldungen)
        {
            Anmelden(sammler, name);
        }

        return sammler.DataSources
            .SelectMany(quelle => quelle.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(verb => new Aufruf(
                    verb.ToUpperInvariant(),
                    Vereinheitlichen(e.RoutePattern.RawText ?? string.Empty))))
            .ToHashSet();
    }

    /// <summary>
    /// Findet im Quelltext des Clients jeden Aufruf samt Verb.
    /// </summary>
    /// <remarks>
    /// Das Verb steht an einer von zwei Stellen: im Namen des Helfers (<c>GetAsync</c>,
    /// <c>PostFormAsync</c>) oder als erstes Argument (<c>SendWithoutResultAsync</c>). Der
    /// Pfad folgt unmittelbar; dass er auch über mehrere Zeilen folgen darf, ist der Grund
    /// für <see cref="RegexOptions.Singleline"/>.
    /// </remarks>
    private static IReadOnlyList<Aufruf> Clientaufrufe()
    {
        // Alle Dienstquellen zusammen. Eine einzelne Datei zu nennen hiess bis zum
        // 15.12.2026, dass die Erweiterungen daneben niemand ansah - und dort standen mehr
        // Aufrufe als in der genannten Datei.
        var quelle = string.Join(
            "\n",
            Directory.EnumerateFiles(
                    Path.Combine(AppContext.BaseDirectory, "Quellen"), "*.cs")
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(File.ReadAllText));

        return Regex.Matches(
                quelle,
                @"\b(?<helfer>\w*Async)\s*(?:<[^()]*>)?\s*\(\s*"
                + @"(?:HttpMethod\.(?<verb>\w+)\s*,\s*)?\$?@?""(?<weg>api/[^""]*)""",
                RegexOptions.Singleline)
            .Select(m => new Aufruf(
                Verb(m.Groups["verb"].Value, m.Groups["helfer"].Value),
                Vereinheitlichen(m.Groups["weg"].Value)))
            .Distinct()
            .ToList();
    }

    /// <summary>Das Verb aus dem Argument, sonst aus dem Namen des Helfers.</summary>
    private static string Verb(string ausArgument, string helfer)
    {
        if (ausArgument.Length > 0)
        {
            return ausArgument.ToUpperInvariant();
        }

        foreach (var kandidat in new[] { "Delete", "Patch", "Post", "Put", "Get" })
        {
            if (helfer.StartsWith(kandidat, StringComparison.Ordinal))
            {
                return kandidat.ToUpperInvariant();
            }
        }

        // Ein Helfer, dessen Name kein Verb nennt. Dann bleibt der Weg, und der Stern passt
        // in der Gegenüberstellung auf jedes Verb — lieber ungenau als gar nicht geprüft.
        return "*";
    }

    /// <summary>
    /// Macht beide Seiten vergleichbar.
    /// </summary>
    /// <remarks>
    /// Was eingesetzt wird, ist beiderseits gleichgültig: Der Client schreibt dort den Wert
    /// einer Variablen hin, der Server den Namen seines Platzhalters samt etwaiger Bedingung.
    /// Was zählt, ist die Form des Weges. Der Fragenteil gehört nicht zum Weg.
    /// </remarks>
    private static string Vereinheitlichen(string weg)
    {
        var ohneFrage = weg.Split('?')[0];
        var ohnePlatzhalter = Regex.Replace(ohneFrage, @"\{[^}]*\}", "{}");

        // Mehrere Platzhalter ohne Trennzeichen dazwischen gelten als einer.
        //
        // Der Anlass: Der Client schreibt $"api/create/{type}{Anhang(...)}", und Anhang()
        // liefert den Fragenteil — „?documentId=5“ oder nichts. Zum Zeitpunkt dieses
        // Vergleichs ist das Fragezeichen noch kein Zeichen im Text, sondern steckt in der
        // Einsetzung; der Schnitt am '?' läuft darum ins Leere.
        //
        // Das verdeckt keinen echten Fehler. Wer „/{a}{b}“ schreibt und zwei Abschnitte
        // meint, hat einen Schrägstrich vergessen — und der Server meldet dafür „/{}/{}“ an,
        // was auch nach dem Zusammenziehen nicht auf „/{}“ passt.
        var zusammengezogen = Regex.Replace(ohnePlatzhalter, @"(?:\{\})+", "{}");

        return "/" + zusammengezogen.Trim('/');
    }

    private static bool Trifft(IReadOnlySet<Aufruf> server, Aufruf aufruf)
        => server.Contains(aufruf)
           || server.Contains(aufruf with { Verb = "*" })
           || (aufruf.Verb == "*" && server.Any(s => s.Weg == aufruf.Weg));

    [Fact]
    public void Jeder_Aufruf_des_Clients_trifft_einen_Endpunkt()
    {
        var server = Serverwege();
        var client = Clientaufrufe();

        // Zuerst messen, ob überhaupt gemessen wird. Fände die Auslese nichts mehr — ein
        // umbenannter Helfer, ein anderer Aufbau der Pfade —, bliebe die Prüfung grün und
        // sagte nichts mehr aus. Eine schweigende Prüfung ist schlimmer als keine: Sie sieht
        // aus wie Deckung.
        // Die Untergrenze zaehlt mit, was wirklich dasteht. Sie stand auf fuenfzig, als nur
        // eine Datei gelesen wurde; seit alle gelesen werden, sind es weit ueber hundert.
        // Eine Grenze, die der Wirklichkeit um das Dreifache hinterherhinkt, faengt den Tag
        // nicht, an dem die Auslese die Haelfte verliert.
        Assert.True(
            client.Count > 150,
            $"Nur {client.Count} Aufrufe im Quelltext des Clients gefunden — die Auslese "
            + "greift nicht mehr.");
        Assert.True(
            server.Count > 50,
            $"Nur {server.Count} Wege beim Server gefunden — die Anmeldung greift nicht mehr.");

        var daneben = client.Where(a => !Trifft(server, a)).ToList();

        Assert.True(
            daneben.Count == 0,
            "Diese Aufrufe macht der Client, aber kein Endpunkt hört darauf:\n  "
            + string.Join("\n  ", daneben));
    }
}
