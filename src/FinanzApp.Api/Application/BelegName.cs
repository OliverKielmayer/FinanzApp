using System.Globalization;
using System.Text.RegularExpressions;

namespace FinanzApp.Api.Application;

/// <summary>
/// Wie ein Beleg heißt, wenn man ihn einem Menschen hinstellt.
/// </summary>
/// <remarks>
/// <para><b>Der Titel ist nicht immer der Name.</b> Ein Scanner nennt jede Seite
/// „Scannen0003“, und dieser Titel landet unverändert am Beleg. Der <em>Dateiname</em> dagegen
/// wird beim Einliefern und beim Zuordnen von der Anwendung gebaut und weiß die Art, das Objekt
/// und das Datum: <c>Arztrechnung_DIAK_Klinikum_2026-04-22.pdf</c>. Steht der Beleg dann in
/// einer Liste, liest dort „Zu erledigen: Scannen0003“ — und niemand kann sagen, worum es geht,
/// ohne das Papier zu öffnen.</para>
/// <para><b>Gelesen, nicht geschrieben.</b> Der gespeicherte Titel bleibt, wie der Scanner ihn
/// vergeben hat. Ihn zu überschreiben hieße, eine Angabe des Benutzers wegzuwerfen, die er
/// später vielleicht selbst pflegt — und <see cref="Data.Entities.Document.HasGeneratedName"/>
/// spricht über den Dateinamen, nicht über den Titel. Hier wird nur hergeleitet, was angezeigt
/// wird.</para>
/// <para><b>Das Datum gehört dazu.</b> Zwei Arztrechnungen desselben Hauses unterscheiden sich
/// im Dateinamen allein durch ihr Datum. Ohne es stünden in der Vorgangsliste zwei Zeilen, die
/// Zeichen für Zeichen gleich heißen.</para>
/// </remarks>
public static class BelegName
{
    /// <summary>
    /// Namen, die ein Gerät vergibt und kein Mensch.
    /// </summary>
    /// <remarks>
    /// <para>Zwei Formen vom Scanner, beide an echten Scans gemessen: <c>Scannen0003</c> — Wort
    /// und laufende Nummer — und <c>Scan_20260820_0001</c> — Wort, Datum, laufende Nummer. Die
    /// zweite braucht eine eigene Gruppe, weil zwischen den Ziffernblöcken wieder ein Trenner
    /// steht.</para>
    /// <para><b>Dazu zwei Formen aus dem Einliefern.</b> Ordnerdienst und Postfach benennen eine
    /// Datei nach ihrem Abdruck oder vergeben eine GUID — und dieser Name wurde zum Titel. Ein
    /// Beleg stand damit als
    /// <c>a1b2c3d4e5f60718293a4b5c6d7e8f901a2b3c4d5e6f708192a3b4c5d6e7f801</c> in der
    /// Dokumentenliste der Immobilie, vierundsechzig Zeichen breit. Schlimmer als hässlich: Er
    /// wurde beim Zuordnen auch nicht umbenannt, denn die Anwendung fasst nur an, was nach
    /// Gerätename aussieht oder von ihr selbst stammt — und ein Abdruck war keines von beidem.
    /// Eine Prüfsumme ist aber so wenig jemandes Name wie <c>Scannen0003</c>.</para>
    /// <para><b>Gemessen an 163 echten Belegen:</b> Neu erfasst werden genau drei Dateinamen und
    /// zwei Titel — zwei GUIDs und ein SHA-256. Kein gepflegter Name fällt mit hinein, und die
    /// Gegenprobe über alles, was lang und fast vokallos ist, findet nichts Übriges. Die
    /// Hexziffern sind eng gefasst: <c>a</c> bis <c>f</c>, nicht <c>a</c> bis <c>z</c>.</para>
    /// <para>Die laufende Nummer darf auch hier dahinter — der Eingang hängt sie an, wenn
    /// derselbe Name zweimal ankommt. Anders als beim Scannerwort braucht sie einen Trenner:
    /// Ziffern sind selbst Hexziffern, und ohne Trenner wäre nicht zu sagen, wo der Abdruck
    /// aufhört.</para>
    /// <para>Bewusst verankert mit <c>^</c> und <c>$</c>: „Scan der Police“ ist ein Titel, den
    /// jemand geschrieben hat, und bleibt stehen.</para>
    /// </remarks>
    public static readonly Regex Geraetename =
        new(@"^(?:(?:scannen|scan|bild|image|img|dokument|document|doc|pdf|datei|file)(?:[ _-]*\d+)*"
            + @"|[0-9a-f]{32,64}(?:[ _-]\d+)*"
            + @"|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}(?:[ _-]\d+)*)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Ein angehängtes Datum im Dateinamen, so wie die Ablage es schreibt.</summary>
    private static readonly Regex NameMitDatum =
        new(@"^(?<stamm>.*?)[ _-]*(?<jahr>\d{4})-(?<monat>\d{2})-(?<tag>\d{2})$",
            RegexOptions.CultureInvariant);

    private static readonly Regex Mehrfach = new(@"\s{2,}", RegexOptions.CultureInvariant);

    /// <summary>
    /// Ein Datum im Dateinamen, als Quelle fuer das Belegdatum.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum nicht <see cref="NameMitDatum"/>?</b> Das Muster dort schneidet das Datum
    /// vom Stamm ab, um den Anzeigenamen zu bauen, und darf deshalb nichts hinter dem Datum
    /// erlauben: Was dahinter steht, unterscheidet zwei Dateien. Aus
    /// <c>Musterbericht_2019-05-17_3</c> und <c>…_4</c> wuerde sonst zweimal
    /// „Musterbericht · 17.05.2019“, und in der Liste staenden zwei Zeilen, die Zeichen fuer
    /// Zeichen gleich heissen — genau das, was diese Klasse verhindern soll.</para>
    /// <para>Fuer das <em>Datum</em> ist der Zusatz dagegen gleichgueltig. Er ist eine laufende
    /// Nummer, die der Browser oder der Eingang anhaengt, wenn derselbe Name zweimal ankommt,
    /// oder eine Uhrzeit, wie die Ablage sie an einen Kassenbon schreibt. Beide sagen nichts
    /// ueber den Tag.</para>
    /// <para><b>Eng gefasst, an der echten Ablage gemessen.</b> Nur die ISO-Form, die die
    /// Anwendung selbst schreibt. Die lockere Suche nach einem Datum irgendwo im Namen fand
    /// genau einen Beleg mehr und nahm dafuer Uhrzeiten und Belegnummern mit.</para>
    /// </remarks>
    private static readonly Regex DateiNameDatum =
        new(@"^.*?[ _-]*(?<jahr>\d{4})-(?<monat>\d{2})-(?<tag>\d{2})"
            + @"(?:[ _-]+\d{1,3}(?:[.:]\d{2})?)*$",
            RegexOptions.CultureInvariant);

    /// <summary>
    /// Der Tag, den der Dateiname nennt — oder <c>null</c>, wenn er keinen nennt.
    /// </summary>
    /// <remarks>
    /// <b>Hergeleitet, nicht abgelesen.</b> Dieser Tag steht nicht auf dem Blatt, sondern im
    /// Namen der Datei. Er ist der beste Zeuge, der ohne Texterkennung auskommt — aber er ist
    /// ein schwaecherer als ein gelesenes Datum und gehoert deshalb hinter jedes solche.
    /// </remarks>
    /// <param name="dateiname">Der Dateiname, mit oder ohne Erweiterung.</param>
    public static DateOnly? DatumAus(string? dateiname)
    {
        var stamm = Path.GetFileNameWithoutExtension(dateiname ?? string.Empty).Trim();
        if (stamm.Length == 0)
        {
            return null;
        }

        var treffer = DateiNameDatum.Match(stamm);
        if (!treffer.Success
            || !int.TryParse(treffer.Groups["jahr"].Value, out var jahr)
            || !int.TryParse(treffer.Groups["monat"].Value, out var monat)
            || !int.TryParse(treffer.Groups["tag"].Value, out var tag))
        {
            return null;
        }

        try
        {
            return new DateOnly(jahr, monat, tag);
        }
        catch (ArgumentOutOfRangeException)
        {
            // Den 31.02. gibt es nicht. Ein Name, der ihn nennt, nennt kein Datum.
            return null;
        }
    }

    /// <summary>Ob dieser Titel von einem Gerät stammt und nichts aussagt.</summary>
    public static bool IstGeraetename(string? titel)
        => titel is { Length: > 0 } && Geraetename.IsMatch(titel.Trim());

    /// <summary>
    /// Der Name, unter dem dieser Beleg einem Menschen vorgestellt wird.
    /// </summary>
    /// <param name="titel">Der gespeicherte Titel.</param>
    /// <param name="dateiname">Der Dateiname, mit Erweiterung.</param>
    /// <param name="dateinameErzeugt">
    /// Ob der Dateiname von der Anwendung stammt. Ist er es nicht, trägt er denselben
    /// Gerätenamen wie der Titel, und der Umweg gewänne nichts.
    /// </param>
    /// <param name="belegdatum">Fällt die Ablage ohne Datum aus, hilft das Datum am Beleg.</param>
    public static string Fuer(
        string? titel, string? dateiname, bool dateinameErzeugt, DateOnly? belegdatum)
    {
        var gepflegt = titel?.Trim() ?? string.Empty;

        if (!dateinameErzeugt || !IstGeraetename(gepflegt))
        {
            return gepflegt;
        }

        var stamm = Path.GetFileNameWithoutExtension(dateiname ?? string.Empty).Trim();
        if (stamm.Length == 0 || IstGeraetename(stamm))
        {
            return gepflegt;
        }

        var datum = belegdatum;
        var treffer = NameMitDatum.Match(stamm);

        if (treffer.Success
            && int.TryParse(treffer.Groups["jahr"].Value, out var jahr)
            && int.TryParse(treffer.Groups["monat"].Value, out var monat)
            && int.TryParse(treffer.Groups["tag"].Value, out var tag)
            && monat is >= 1 and <= 12 && tag is >= 1 and <= 31)
        {
            // Das Datum aus dem Namen schlägt das am Beleg: Es ist dasselbe, und wo es das
            // einmal nicht ist, steht der Name näher an dem, was der Benutzer sieht.
            try
            {
                datum = new DateOnly(jahr, monat, tag);
                stamm = treffer.Groups["stamm"].Value;
            }
            catch (ArgumentOutOfRangeException)
            {
                // 2026-02-31 gibt es nicht. Dann bleibt der Stamm, wie er ist.
            }
        }

        // Nur der Unterstrich wird zum Leerzeichen. Der Bindestrich bleibt: Die Ablage trennt
        // ihre Felder mit Unterstrichen, und was dazwischen einen Bindestrich trägt, trug ihn
        // schon vorher — „Buche-Regalbrett“ ist ein Wort und keine zwei.
        var lesbar = Mehrfach.Replace(stamm.Replace('_', ' '), " ").Trim();

        if (lesbar.Length == 0)
        {
            return gepflegt;
        }

        return datum is { } wann
            ? $"{lesbar} · {wann.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}"
            : lesbar;
    }
}
