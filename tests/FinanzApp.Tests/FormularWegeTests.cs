using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Jedes Feld einer Anlege- oder Bearbeitungsmaske hat einen Hinweg und einen Rückweg.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Am 29.12.2026 trugen die Policenmasken zwei Lücken derselben
/// Art. Die Versicherungssumme wurde an der Police <em>angezeigt</em>, hatte aber in keinem
/// Formular ein Feld — der einzige Schreiber im ganzen Server waren die Beispieldaten, und im
/// Bestand trug sie keine einzige Police. Und das Feld „Statusbericht“ stand im
/// Bearbeiten-Formular, weil es aus demselben Bauer kommt wie das Anlegen, wurde dort aber
/// nicht gelesen: Wer ein Datum eintrug und speicherte, verlor es stillschweigend.</para>
/// <para><b>Was beide gemeinsam haben.</b> Ein Formularfeld hängt an drei Stellen, die
/// auseinanderlaufen können, ohne dass irgendetwas bricht:</para>
/// <list type="number">
/// <item><description>der <b>Bauer</b> (<c>…FormAsync</c>), der es hinstellt,</description></item>
/// <item><description>der <b>Schreibweg</b> (<c>Create…</c>/<c>Update…</c>), der es liest,</description></item>
/// <item><description>der <b>Rückweg</b> (<c>ReadValuesAsync</c>), der es beim Bearbeiten
/// wieder füllt.</description></item>
/// </list>
/// <para>Fehlt der Schreibweg, verfällt die Eingabe. Fehlt der Rückweg, steht das Feld beim
/// Bearbeiten leer und eine gepflegte Angabe wird beim bloßen Speichern gelöscht. Beides sieht
/// man der Maske nicht an, und keine andere Prüfung dieser Anwendung sah es.</para>
/// </remarks>
public sealed class FormularWegeTests
{
    private static string Dienst => File.ReadAllText(
        Path.Combine(Quelltext.Wurzel(), "src", "FinanzApp.Api", "Application", "CreateFormService.cs"));

    /// <summary>Die Feldschlüssel je Formularbauer.</summary>
    private static Dictionary<string, HashSet<string>> Formulare()
    {
        var text = Dienst.Replace("\r\n", "\n");
        Dictionary<string, HashSet<string>> alle = [];

        foreach (Match m in Regex.Matches(text, @"private .*?(\w+)Form(?:Async)?\("))
        {
            var name = m.Groups[1].Value;
            var ab = text[m.Index..];
            var ende = ab.IndexOf("\n    }", StringComparison.Ordinal);
            if (ende < 0) { continue; }

            var schluessel = Regex.Matches(ab[..ende], @"(?:Text|Money|Date|Choice|Number)\(""(\w+)""")
                .Select(t => t.Groups[1].Value)
                .ToHashSet();

            if (schluessel.Count > 0) { alle[name] = schluessel; }
        }

        return alle;
    }

    /// <summary>Was <c>ReadValuesAsync</c> je Typ zurückgibt — durchfallende Labels zusammengefasst.</summary>
    private static Dictionary<string, HashSet<string>> Rueckwege()
    {
        // Ohne Annahme ueber das Zeilenende: Die Quelldateien liegen hier mit CRLF, und ein
        // gesuchtes "\n" nach dem Methodenkopf fand am 29.12.2026 gar nichts. Die beiden
        // Pruefungen darunter wurden dadurch gruen, ohne irgendetwas zu pruefen -- gefangen
        // allein vom Mindestfang.
        var text = Dienst.Replace("\r\n", "\n");
        var ab = text.IndexOf("private async Task<Dictionary<string, string?>?> ReadValuesAsync",
            StringComparison.Ordinal);

        if (ab < 0) { return []; }

        var rumpf = text[ab..];
        var bis = rumpf.IndexOf("\n    private ", 10, StringComparison.Ordinal);
        if (bis > 0) { rumpf = rumpf[..bis]; }

        Dictionary<string, HashSet<string>> alle = [];

        // Mehrere case-Zeilen vor einem Rumpf teilen sich dessen Schlüssel.
        foreach (Match m in Regex.Matches(
            rumpf, @"((?:\s*case CreateObjectType\.\w+:)+)((?:(?!case CreateObjectType)[\s\S])*)"))
        {
            var keys = Regex.Matches(m.Groups[2].Value, @"\[""(\w+)""\]")
                .Select(t => t.Groups[1].Value)
                .ToHashSet();

            foreach (Match n in Regex.Matches(m.Groups[1].Value, @"CreateObjectType\.(\w+)"))
            {
                alle[n.Groups[1].Value] = keys;
            }
        }

        return alle;
    }

    [Fact]
    public void Die_Suche_findet_Formulare_und_Rueckwege()
    {
        // Mindestfang: Findet der Leser nichts, prüft alles Weitere nichts — und beide
        // Ausdrücke lasen schon einmal am Ziel vorbei.
        var formulare = Formulare();
        var rueckwege = Rueckwege();

        Assert.True(formulare.Count >= 10, $"nur {formulare.Count} Formulare gefunden");
        Assert.True(rueckwege.Count >= 10, $"nur {rueckwege.Count} Rückwege gefunden");
        Assert.Contains("Protection", rueckwege.Keys);
        Assert.Contains("Pension", rueckwege.Keys);
    }

    /// <summary>
    /// <b>Jedes Feld wird irgendwo gelesen.</b>
    /// </summary>
    /// <remarks>
    /// Sonst nimmt die Maske eine Eingabe an und wirft sie weg — der Anwender sieht einen
    /// Erfolg und hat nichts gespeichert.
    /// </remarks>
    [Fact]
    public void Kein_Feld_ohne_Schreibweg()
    {
        var gelesen = Regex.Matches(Dienst, @"Value\(values, ""(\w+)""\)")
            .Select(m => m.Groups[1].Value)
            .ToHashSet();

        List<string> offen = [];

        foreach (var (name, keys) in Formulare())
        {
            foreach (var k in keys.Where(k => !gelesen.Contains(k)).Order())
            {
                offen.Add($"{name}Form: \"{k}\" steht in der Maske, wird aber nirgends gelesen");
            }
        }

        Assert.True(offen.Count == 0, string.Join(Environment.NewLine, offen));
    }

    /// <summary>
    /// <b>Jedes Feld kommt beim Bearbeiten gefüllt zurück.</b>
    /// </summary>
    /// <remarks>
    /// Sonst steht es leer da, der Anwender speichert, und eine gepflegte Angabe ist weg —
    /// ohne dass er etwas angefasst hätte. Felder, die beim Bearbeiten absichtlich nicht
    /// wiederkehren, gehören in <see cref="OhneRueckweg"/> und brauchen dort eine Begründung.
    /// </remarks>
    [Fact]
    public void Kein_Feld_ohne_Rueckweg()
    {
        var rueckwege = Rueckwege();
        List<string> offen = [];

        foreach (var (name, keys) in Formulare())
        {
            // Der Formularbauer heißt wie der Typ — "ProtectionFormAsync" zu "Protection".
            if (!rueckwege.TryGetValue(name, out var zurueck)) { continue; }

            foreach (var k in keys.Where(k => !zurueck.Contains(k) && !OhneRueckweg.Contains(k)).Order())
            {
                offen.Add($"{name}Form: \"{k}\" kommt beim Bearbeiten nicht zurück");
            }
        }

        Assert.True(offen.Count == 0, string.Join(Environment.NewLine, offen));
    }

    /// <summary>Felder, die beim Bearbeiten mit Absicht nicht wiederkehren.</summary>
    /// <remarks>
    /// Leer, und das ist der Normalfall. Wer hier etwas einträgt, schreibt dazu, warum das
    /// Feld beim zweiten Öffnen leer bleiben darf, ohne dass dabei etwas verlorengeht.
    /// </remarks>
    private static readonly HashSet<string> OhneRueckweg = [];
}
