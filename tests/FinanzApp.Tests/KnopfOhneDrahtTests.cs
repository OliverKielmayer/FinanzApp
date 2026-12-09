using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Knöpfe, die nur einen Hinweis zeigen.
/// </summary>
/// <remarks>
/// <para>„Aufgabe anlegen“ sagte bis zum 09.12.2026 <em>„Aufgabe anlegen folgt“</em> — und
/// dahinter lag die vollständige Kette: der Aufruf im Client, der Endpunkt, der Dienst, der
/// Vertrag mit Titel, Beschreibung, Frist und Ziel. Es fehlte der <c>@onclick</c>. Dasselbe
/// Muster trat an einem einzigen Tag dreimal auf.</para>
/// <para><b>Was diese Prüfung tut.</b> Sie hält die Liste fest. Ein neuer Knopf, der nur einen
/// Hinweis zeigt, taucht hier auf und muss eingetragen werden; wer einen verdrahtet, trägt ihn
/// aus. Beides ist eine Zeile — aber keines geschieht mehr unbemerkt, und die Liste beantwortet
/// die Frage, mit der jede dieser drei Entdeckungen anfing: <em>Was ist hier eigentlich noch
/// Attrappe?</em></para>
/// <para>Geprüft wird auf <c>Toasts.Show</c> mit einem Text, der auf „folgt“ endet. Das ist die
/// Form, die das Projekt für „gibt es noch nicht“ gewählt hat; ein Hinweis mit anderem Wortlaut
/// fiele nicht auf — dafür steht die Liste hier so kurz, dass ein fremder Eintrag auffällt.</para>
/// </remarks>
public sealed class KnopfOhneDrahtTests
{
    /// <summary>
    /// Was noch nicht gebaut ist, Bildschirm für Bildschirm.
    /// </summary>
    /// <remarks>
    /// Keine Nummern: Zeilen verschieben sich. Der Text im Hinweis ist eindeutig genug.
    /// </remarks>
    private static readonly HashSet<string> Angekuendigt =
    [
        "Accounts.razor: Split-Buchung folgt",
        "DocumentPane.razor: Ordnersuche folgt",
        "Loan.razor: Sondertilgung folgt",
        "MedicalBillDetail.razor: Erinnerung folgt",
        "MedicalBillDetail.razor: Nachfrage folgt",
    ];

    [Fact]
    public void Kein_Knopf_kuendigt_etwas_an_das_hier_nicht_steht()
        => Assert.Equal(Angekuendigt, Gefunden());

    /// <summary>
    /// Die Liste zeigt auf wirklich vorhandene Stellen.
    /// </summary>
    /// <remarks>
    /// Ohne diese Richtung wäre die Prüfung oben halb: Wer einen Knopf verdrahtet und den
    /// Eintrag stehen lässt, hinterließe eine Liste, die etwas behauptet, was es nicht mehr
    /// gibt — und die nächste Durchsicht suchte eine Attrappe, die längst keine ist.
    /// </remarks>
    [Fact]
    public void Die_Liste_fuehrt_nichts_das_es_nicht_mehr_gibt()
        => Assert.Empty(Angekuendigt.Except(Gefunden()));

    /// <summary>
    /// Die Prüfung sieht überhaupt etwas.
    /// </summary>
    /// <remarks>
    /// Fände der Ausdruck nichts — weil die Bildschirme nicht mitkopiert wurden oder weil das
    /// Projekt die Form des Hinweises geändert hat —, wären beide Prüfungen oben still und
    /// grün. Eine Messung, die nie etwas misst, sagt nichts.
    /// </remarks>
    [Fact]
    public void Der_Ausdruck_findet_die_vorhandenen_Hinweise()
        => Assert.NotEmpty(Gefunden());

    /// <summary>Jeder Bildschirm, der einen solchen Knopf trägt — Datei und Hinweistext.</summary>
    private static HashSet<string> Gefunden()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");
        HashSet<string> treffer = [];

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories))
        {
            // Kommentare zählen nicht: Ein Hinweis über einem Knopf ist kein Knopf.
            var text = Regex.Replace(
                File.ReadAllText(datei), "@[*].*?[*]@", " ", RegexOptions.Singleline);

            // Der Hinweistext muss auf „folgt“ enden — das schließende Anführungszeichen im
            // Ausdruck sorgt dafür. Ein Satz, in dem das Wort nur vorkommt, ist keine Attrappe.
            foreach (Match fund in Regex.Matches(text, "Toasts\\.Show\\(\"([^\"]*folgt)\""))
            {
                treffer.Add($"{Path.GetFileName(datei)}: {fund.Groups[1].Value}");
            }
        }

        return treffer;
    }
}
