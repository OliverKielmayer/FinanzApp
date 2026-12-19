using System.Net.Sockets;
using MailKit;
using MailKit.Security;

namespace FinanzApp.Mail;

/// <summary>Aus einer Ausnahme einen Satz machen, der sagt, wo es stehen blieb.</summary>
/// <remarks>
/// <para>Ein Postfachzugang scheitert in Stufen: Namen auflösen, verbinden, verschlüsseln,
/// anmelden, Ordner öffnen. Welche Stufe erreicht war, ist die einzige Auskunft, die beim
/// Suchen hilft — und genau die ging verloren, solange die Meldung der Ausnahme roh
/// durchgereicht wurde.</para>
/// <para>Anlass war ein echter Fall: In der Kontenzeile stand „A task was canceled.“ Das ist
/// englisch, es nennt keine Stufe, und es sagt nicht einmal, ob der Server geantwortet hat.
/// Der Zugang war in Wahrheit richtig eingetragen; still war allein der Weg dorthin.</para>
/// <para>Das Kennwort steht hier nirgends, auch nicht in einem Zweig: Die Meldung landet in
/// der Datenbank und auf dem Schirm.</para>
/// </remarks>
public static class MailProblem
{
    /// <summary>Der Grund in einem Satz, auf Deutsch, mit der Stufe darin.</summary>
    /// <param name="ex">Was schiefging.</param>
    /// <param name="host">Der Server aus dem Zugang — darf in der Meldung stehen.</param>
    /// <param name="folder">Der eingetragene Ordner. Leer heißt Posteingang.</param>
    public static string Beschreiben(Exception ex, string? host = null, string? folder = null)
    {
        var server = string.IsNullOrWhiteSpace(host) ? "dem Server" : $"„{host.Trim()}“";

        return Kern(ex) switch
        {
            // Der Ordner ist die letzte Stufe: Wer hier scheitert, hat verbunden UND
            // angemeldet. Das gehört in die Meldung, sonst sucht man wieder beim Kennwort.
            FolderNotFoundException f =>
                $"Den Ordner „{Ordnername(f, folder)}“ gibt es dort nicht. "
                + "Verbindung und Anmeldung stehen — nur der Ordnername passt nicht.",

            ServiceNotAuthenticatedException or AuthenticationException =>
                $"{server} hat Benutzername oder Kennwort nicht angenommen. "
                + "Die Verbindung selbst steht.",

            SslHandshakeException =>
                $"Die verschlüsselte Verbindung zu {server} kam nicht zustande. "
                + "Meist passen Port und Verschlüsselung nicht zusammen: 993 mit SSL, 143 ohne.",

            SocketException s => s.SocketErrorCode switch
            {
                SocketError.HostNotFound or SocketError.NoData =>
                    $"{server} ist unbekannt — der Name lässt sich nicht auflösen. Vertippt?",

                SocketError.ConnectionRefused =>
                    $"{server} hat die Verbindung abgewiesen. "
                    + "Auf diesem Port nimmt nichts an — meist ist es der falsche.",

                SocketError.TimedOut =>
                    Schweigen(server),

                _ => $"Die Verbindung zu {server} kam nicht zustande ({s.SocketErrorCode}).",
            },

            // Die wichtigste Zeile: Genau hierher führt ein Server, dessen Antwort ausbleibt,
            // statt abgewiesen zu werden — und genau hier stand vorher „A task was canceled.“
            TimeoutException or OperationCanceledException => Schweigen(server),

            var sonst => Kurz(sonst),
        };
    }

    /// <summary>Ob der Server die Anmeldung abgelehnt hat — und nicht bloß geschwiegen.</summary>
    /// <remarks>
    /// <para>Der Unterschied entscheidet, ob ein Wiederholen Sinn hat. Ein Aussetzer geht
    /// vorüber; ein abgelehntes Kennwort wird durch Wiederholen nicht richtig. Es wird nur
    /// alle fünf Minuten erneut vorgetragen, und das lässt kein Anbieter lange zu.</para>
    /// <para>Genau so ging am 15.12.2026 der Zugang zu einem Postfach verloren: Ein
    /// vertippter Benutzername erzeugte Fehlanmeldungen, der Anbieter sperrte daraufhin die
    /// Herkunft — und damit auch den Weg, der mit richtigen Daten seit Wochen lief. Drei
    /// Tage später war er immer noch zu.</para>
    /// <para><see cref="SslHandshakeException"/> fällt ausdrücklich heraus. Sie erbt von
    /// derselben Wurzel wie die abgelehnte Anmeldung, meint aber etwas ganz anderes: Es kam
    /// gar nicht erst zu einer Anmeldung. Wer sie mitzählt, verriegelt ein Konto wegen eines
    /// Zertifikats.</para>
    /// </remarks>
    public static bool IstAnmeldungAbgelehnt(Exception ex)
        => Kern(ex) is (ServiceNotAuthenticatedException or AuthenticationException)
            and not SslHandshakeException;

    /// <summary>Die erste Zeile, gedeckelt — für alles, wofür es keinen eigenen Satz gibt.</summary>
    /// <remarks>
    /// Nur die erste Zeile: Mancher Server schickt bei abgelehnter Anmeldung den
    /// Benutzernamen zurück, und eine mehrzeilige Serverantwort in einer Tabellenzelle wäre
    /// unlesbar.
    /// </remarks>
    public static string Kurz(Exception ex)
    {
        var text = ex.Message.Split('\n')[0].Trim();
        return text.Length <= 300 ? text : text[..300] + " …";
    }

    private static string Schweigen(string server)
        => $"{server} hat nicht geantwortet — Zeitüberschreitung. Entweder ist er nicht "
         + "erreichbar, oder etwas auf dem Weg verschluckt die Verbindung. Eine abgewiesene "
         + "Verbindung sähe anders aus.";

    /// <summary>Den Ordnernamen aus der Ausnahme, sonst den eingetragenen.</summary>
    /// <remarks>
    /// MailKit füllt <c>FolderName</c> nicht immer. Der eingetragene Wert ist dann die
    /// bessere Auskunft als ein leeres Paar Anführungszeichen.
    /// </remarks>
    private static string Ordnername(FolderNotFoundException f, string? folder)
        => !string.IsNullOrWhiteSpace(f.FolderName) ? f.FolderName.Trim()
         : !string.IsNullOrWhiteSpace(folder) ? folder.Trim()
         : "Posteingang";

    /// <summary>Durch die Hüllen bis zu dem, was wirklich schiefging.</summary>
    /// <remarks>
    /// Ein <see cref="SocketException"/> kommt fast nie nackt an: Er steckt in einer
    /// <see cref="AggregateException"/> oder unter einer MailKit-Hülle. Ohne das Auspacken
    /// trifft keiner der Zweige oben, und es bliebe bei der englischen Rohmeldung.
    /// </remarks>
    private static Exception Kern(Exception ex)
    {
        var lauf = ex is AggregateException a ? a.GetBaseException() : ex;

        for (var tiefe = 0; tiefe < 8; tiefe++)
        {
            if (lauf is FolderNotFoundException or ServiceNotAuthenticatedException
                or AuthenticationException or SslHandshakeException or SocketException
                or TimeoutException or OperationCanceledException)
            {
                return lauf;
            }

            if (lauf.InnerException is null)
            {
                return lauf;
            }

            lauf = lauf.InnerException;
        }

        return lauf;
    }
}
