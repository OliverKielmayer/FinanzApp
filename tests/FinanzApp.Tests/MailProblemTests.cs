using System.Net.Sockets;
using FinanzApp.Mail;
using MailKit;
using MailKit.Security;

namespace FinanzApp.Tests;

/// <summary>
/// Dass der Grund eines gescheiterten Postfachzugangs die Stufe nennt, auf der es stehen
/// blieb — und zwar auf Deutsch.
/// </summary>
/// <remarks>
/// Anlass war ein echter Fall am 18.12.2026: In der Kontenzeile stand „A task was canceled.“
/// Der Zugang war richtig eingetragen, der Server antwortete nur nicht. Aus dem Satz war
/// weder das eine noch das andere zu lesen.
/// </remarks>
public class MailProblemTests
{
    private const string Server = "imap.beispiel.test";

    [Fact]
    public void Eine_ausbleibende_Antwort_heisst_Zeitueberschreitung_und_nicht_abgebrochen()
    {
        var satz = MailProblem.Beschreiben(new TaskCanceledException(), Server);

        Assert.Contains("Zeitüberschreitung", satz);
        Assert.Contains(Server, satz);

        // Die Rohmeldung lautet „A task was canceled.“ — genau die soll nicht durchkommen.
        Assert.DoesNotContain("canceled", satz, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Eine_abgewiesene_Verbindung_ist_nicht_dasselbe_wie_Schweigen()
    {
        var satz = MailProblem.Beschreiben(
            new SocketException((int)SocketError.ConnectionRefused), Server);

        Assert.Contains("abgewiesen", satz);

        // Der Unterschied ist die ganze Auskunft: Abgewiesen heißt, der Rechner hat
        // geantwortet. Schweigen heißt, es kam nichts zurück.
        Assert.DoesNotContain("Zeitüberschreitung", satz);
    }

    [Fact]
    public void Ein_unbekannter_Server_wird_als_unbekannt_benannt()
    {
        var satz = MailProblem.Beschreiben(
            new SocketException((int)SocketError.HostNotFound), Server);

        Assert.Contains("auflösen", satz);
        Assert.DoesNotContain("Zeitüberschreitung", satz);
    }

    [Fact]
    public void Eine_abgelehnte_Anmeldung_sagt_dass_die_Verbindung_steht()
    {
        var satz = MailProblem.Beschreiben(
            new AuthenticationException("LOGIN failed"), Server);

        Assert.Contains("Kennwort", satz);
        Assert.Contains("Verbindung selbst steht", satz);
    }

    [Fact]
    public void Ein_fehlender_Ordner_sagt_dass_Verbindung_und_Anmeldung_stehen()
    {
        var satz = MailProblem.Beschreiben(
            new FolderNotFoundException("Archiv"), Server, "Archiv");

        Assert.Contains("Archiv", satz);
        Assert.Contains("Anmeldung", satz);

        // Wer hier landet, hat sich erfolgreich angemeldet. Stünde dort etwas vom Kennwort,
        // suchte der Nutzer an der falschen Stelle.
        Assert.DoesNotContain("nicht angenommen", satz);
    }

    [Fact]
    public void Der_Grund_wird_auch_unter_einer_Huelle_gefunden()
    {
        // So kommt ein Verbindungsfehler in Wirklichkeit an: nie nackt.
        var verpackt = new IOException(
            "Fehler beim Verbinden",
            new SocketException((int)SocketError.ConnectionRefused));

        Assert.Contains("abgewiesen", MailProblem.Beschreiben(verpackt, Server));
    }

    [Fact]
    public void Auch_mehrere_Huellen_tief_wird_der_Grund_gefunden()
    {
        var tief = new InvalidOperationException("aussen",
            new IOException("mitte",
                new SocketException((int)SocketError.HostNotFound)));

        Assert.Contains("auflösen", MailProblem.Beschreiben(tief, Server));
    }

    [Fact]
    public void Ohne_Server_steht_kein_leeres_Paar_Anfuehrungszeichen_da()
    {
        var satz = MailProblem.Beschreiben(new TaskCanceledException());

        Assert.Contains("dem Server", satz);
        Assert.DoesNotContain("„“", satz);
    }

    [Fact]
    public void Wofuer_es_keinen_Satz_gibt_kommt_die_erste_Zeile_gedeckelt()
    {
        var lang = new InvalidOperationException(
            new string('x', 400) + "\nzweite Zeile");

        var satz = MailProblem.Beschreiben(lang, Server);

        Assert.StartsWith(new string('x', 300), satz);
        Assert.EndsWith("…", satz);
        Assert.DoesNotContain("zweite Zeile", satz);
    }
}
