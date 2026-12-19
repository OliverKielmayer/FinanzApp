using FinanzApp.Mail;

namespace FinanzApp.Api.Application;

/// <summary>
/// Wie ein Anhang heißt, der aus einer Mail kommt.
/// </summary>
/// <remarks>
/// <para><b>Geschrieben, nicht gelesen</b> — anders als bei <see cref="BelegName"/>. Dort
/// gibt es einen Titel, den ein Mensch oder ein Gerät vergeben hat, und die Anwendung legt
/// beim Anzeigen nur einen besseren darüber. Hier gibt es gar keinen: Beim Einliefern fällt
/// der Titel auf den Dateinamen zurück, und der stammt aus dem System des Absenders.</para>
/// <para>Am 19.12.2026 kam die erste übernommene Mail an. Der Anhang war eine
/// Privatkundenrechnung; im Beleg-Eingang stand sie als nackte Ziffernfolge. Der Betreff
/// derselben Mail sagte, worum es geht — er lag an, wurde aber nicht weitergereicht.</para>
/// <para><b>Der Betreff gewinnt.</b> Ihn hat der Benutzer gesehen, als er „Übernehmen"
/// drückte; der Dateiname ist meist eine Vorgangsnummer beim Absender. Nur wenn der Betreff
/// nichts hergibt, bleibt der Dateiname — dann ist eine Ziffernfolge immer noch besser als
/// „(ohne Betreff)".</para>
/// </remarks>
public static class MailTitle
{
    /// <summary>So lang darf ein Titel in der Ablage sein.</summary>
    private const int Grenze = 200;

    /// <summary>Der Titel für einen Anhang — aus dem Betreff, sonst aus dem Dateinamen.</summary>
    /// <param name="betreff">Der Betreff der Mail, wie er auch am Vorgang steht.</param>
    /// <returns>
    /// <c>null</c>, wenn der Betreff nichts hergibt — dann setzt die Ablage selbst den
    /// Dateinamen ein, und zwar genau so, wie sie es ohne diese Regel täte.
    /// </returns>
    public static string? Fuer(string? betreff)
    {
        var gewaehlt = Brauchbar(betreff) ? betreff!.Trim() : null;
        if (gewaehlt is null)
        {
            return null;
        }

        // Zeilenumbrüche und doppelte Leerzeichen: Ein Betreff kann über mehrere Zeilen
        // kodiert ankommen, und in einer Liste zerrisse das die Zeile.
        gewaehlt = string.Join(' ', gewaehlt.Split(
            (char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        return Kuerzen(gewaehlt);
    }

    /// <summary>Ob ein Betreff etwas sagt.</summary>
    private static bool Brauchbar(string? betreff)
        => !string.IsNullOrWhiteSpace(betreff)
        && !betreff.Trim().Equals(MailText.OhneBetreff, StringComparison.Ordinal);

    /// <summary>
    /// Auf die Grenze der Ablage, aber nicht mitten im Wort.
    /// </summary>
    /// <remarks>
    /// Ohne das Kürzen wirft die Datenbank einen langen Betreff zurück, und die ganze
    /// Übernahme scheitert an einer Zeichenkette — während die Mail und ihr Anhang völlig in
    /// Ordnung sind. Das Auslassungszeichen sagt, dass hier etwas fehlt.
    /// </remarks>
    private static string Kuerzen(string wert)
    {
        if (wert.Length <= Grenze)
        {
            return wert;
        }

        var schnitt = wert[..(Grenze - 1)];
        var luecke = schnitt.LastIndexOf(' ');

        // Nur wenn danach noch etwas Lesbares übrig bleibt: Ein Betreff ohne jedes Leerzeichen
        // (eine lange Kennung etwa) wuerde sonst auf nichts zusammenfallen.
        if (luecke > Grenze / 2)
        {
            schnitt = schnitt[..luecke];
        }

        return schnitt.TrimEnd() + "…";
    }
}
