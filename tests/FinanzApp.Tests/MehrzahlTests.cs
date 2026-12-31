using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Wo eine Zahl ein Hauptwort in die Mehrzahl setzt, steht auch das Zeitwort in der Mehrzahl.
/// </summary>
/// <remarks>
/// <para>Der Löschkasten am Beleg las bei mehreren „Verknüpfungen entfällt". Die Stelle
/// beugte das Hauptwort nach der Zahl und ließ das Zeitwort stehen — ein halber Plural.
/// Sichtbar wurde es erst, als beim Anhängen eines Objekts die dritte Verknüpfung dazukam:
/// Bei einer einzigen liest sich der Satz richtig.</para>
/// <para>Es war ein Einzelfall. Der Rest der Anwendung beugt beides, „Zeile ergibt" gegen
/// „Zeilen ergeben", „hing" gegen „hingen", „Kategorie steigt" gegen „Kategorien steigen".
/// Geprüft wird trotzdem allgemein, denn jede neue Meldung kann denselben Weg nehmen.</para>
/// <para><b>Zwei Gestalten, zwei Prüfungen.</b> Die erste Fassung kannte nur die eine — ein
/// ausgeschriebenes Hauptwort in der Mehrzahl — und blieb beim echten Fehler grün, weil dort
/// im Quelltext die Einzahl steht und die Endung erst beim Zeichnen angehängt wird. Erst die
/// Eichung hat das gezeigt: Die Prüfung meldete einzig den Kommentar daneben, der den Fehler
/// als Beispiel zitierte. Eine Prüfung, die den Anlass ihrer Entstehung nicht fängt, prüft
/// nichts.</para>
/// <para>Kommentare werden mitgelesen, und das bleibt so. Eine Zeilenprüfung erkennt den
/// Anfang eines mehrzeiligen Kommentars nicht, und eine halbe Erkennung wäre schlechter als
/// keine. Wer den Fehler im Quelltext erklärt, schreibt das Beispiel ohne Zahl davor.</para>
/// </remarks>
public class MehrzahlTests
{
    /// <summary>Hauptwörter, die in Meldungen dieser Anwendung in der Mehrzahl auftreten.</summary>
    private static readonly string[] Mehrzahl =
    [
        "Verknüpfungen", "Belege", "Buchungen", "Zeilen", "Dokumente", "Verträge",
        "Rechnungen", "Positionen", "Sätze", "Kategorien", "Zeiträume", "Erinnerungen",
        "Vorgänge", "Konten", "Depots", "Fahrzeuge", "Objekte", "Anlagen", "Policen",
        "Seiten", "Eingänge", "Werte", "Felder", "Ordner", "Fächer", "Arten",
    ];

    /// <summary>Zeitwörter in der Einzahl, die nach einer Mehrzahl falsch stehen.</summary>
    private static readonly string[] Einzahl =
    [
        "entfällt", "steht", "hängt", "ist", "wird", "liegt", "gilt", "fehlt", "gehört",
        "zeigt", "bleibt", "ergibt", "stammt", "kommt", "läuft", "zählt", "trägt", "passt",
        "geht", "hat", "muss", "kann", "soll", "wartet", "fehlte", "hing",
    ];

    /// <summary>
    /// Erste Gestalt: Eine Zahl, ein ausgeschriebenes Hauptwort in der Mehrzahl, ein
    /// Zeitwort in der Einzahl.
    /// </summary>
    /// <remarks>
    /// <para>Gesucht wird nur, wo wirklich eine Zahl davorsteht. Ohne diese Bedingung
    /// schlüge „Die Zahl der Belege ist falsch" an, und dort ist die Einzahl richtig: Das
    /// Satzsubjekt ist die Zahl und nicht die Belege.</para>
    /// <para>Zeilenweise und mit begrenzten Zeichenklassen. Ein <c>.*?</c> über eine ganze
    /// Quelldatei sprengt den Kellerspeicher der Regex-Maschine — siehe <see cref="Quelltext"/>.</para>
    /// </remarks>
    [Fact]
    public void Nach_einer_Zahl_steht_das_Zeitwort_in_der_Mehrzahl()
    {
        var regel = new Regex(
            @"(\{[^{}""]{1,60}\}|@[\w.()\[\]]{1,40}|\b\d{1,9})\s+"
            + "(" + string.Join("|", Mehrzahl) + @")\s+"
            + "(" + string.Join("|", Einzahl) + @")\b",
            RegexOptions.Compiled);

        Pruefe(regel, "Mehrzahl beim Hauptwort, Einzahl beim Zeitwort");
    }

    /// <summary>
    /// Zweite Gestalt: Eine Endung, die zur Laufzeit angehängt wird, dann ein Zeitwort in
    /// der Einzahl.
    /// </summary>
    /// <remarks>
    /// Steht das Zeitwort <em>innerhalb</em> der Verzweigung, ist alles in Ordnung: Dann
    /// wird es mitgebeugt, wie an „Zeile ergibt" gegen „Zeilen ergeben". Gesucht wird nur,
    /// was hinter der schließenden Klammer steht und darum unveränderlich ist.
    /// </remarks>
    [Fact]
    public void Eine_angehaengte_Endung_beugt_auch_das_Zeitwort()
    {
        var regel = new Regex(
            @"== 1 \?[^{}]{0,80}\)\}\s+(" + string.Join("|", Einzahl) + @")\b",
            RegexOptions.Compiled);

        Pruefe(regel, "Die Endung wird angehängt, das Zeitwort bleibt in der Einzahl");
    }

    /// <summary>Zeiteinheiten, die nach einer Eins in die Einzahl gehören.</summary>
    private static readonly string[] Zeiteinheiten =
        ["Tage", "Tagen", "Monate", "Monaten", "Jahre", "Jahren", "Wochen"];

    /// <summary>
    /// Dritte Gestalt: Eine Zahl, dann eine Zeiteinheit in der Mehrzahl — und niemand hat
    /// bedacht, dass die Zahl eins sein kann.
    /// </summary>
    /// <remarks>
    /// <para>Der Anlass stand auf der Policenseite: „noch 1 Tage". Dieselbe Stelle gab es in
    /// der Vorgangsliste als „fällig in 1 Tagen", und die Suche fand mehr als ein Dutzend
    /// weitere. Alle waren jahrelang unsichtbar, denn bei jeder Zahl außer eins liest sich die
    /// Mehrzahl richtig — und die Eins trifft eine Frist nur an einem einzigen Tag.</para>
    /// <para>Die Hausform ist <see cref="GermanFormat.Tage"/> und ihre Geschwister. Sie geben
    /// die Zahl mit heraus, weshalb nach der Berichtigung gar keine Einheit mehr hinter einem
    /// Platzhalter steht und diese Prüfung von selbst schweigt.</para>
    /// <para><b>Drei Ausnahmen, und warum sie keine Löcher sind.</b> Ein Platzhalter mit
    /// Formatzusatz (<c>{… :0}</c>) ist eine Konstante oder eine Uhrzeit und zählt nichts.
    /// Eine Dezimalzahl trägt immer die Mehrzahl, „1,0 Tage" ist richtig. Und wo eine
    /// Hand-Verzweigung auf <c>== 1</c> steht, ist bereits gebeugt — auch wenn sie zwei
    /// Zeilen höher beginnt, denn ein mehrzeiliger Bedingungsausdruck ist hier die Regel und
    /// nicht die Ausnahme.</para>
    /// <para><see cref="GermanFormat"/> selbst bleibt außen vor: Dort stehen die Formen, dort
    /// werden sie gebeugt, und die Beispiele in den Erläuterungen sähen sonst wie Fehler aus.</para>
    /// </remarks>
    [Fact]
    public void Eine_Zahl_vor_einer_Zeiteinheit_beugt_auch_die_Einheit()
    {
        var regel = new Regex(
            @"(\{[^{}""]{1,80}\}|@[\w.()\[\]?]{1,60})\s+"
            + "(" + string.Join("|", Zeiteinheiten) + @")\b",
            RegexOptions.Compiled);

        var funde = new List<string>();
        foreach (var datei in Quelldateien())
        {
            if (Path.GetFileName(datei) == "GermanFormat.cs")
            {
                continue;
            }

            var zeilen = File.ReadAllLines(datei);
            for (var i = 0; i < zeilen.Length; i++)
            {
                var treffer = regel.Match(zeilen[i]);
                if (!treffer.Success)
                {
                    continue;
                }

                var platzhalter = treffer.Groups[1].Value;
                if (platzhalter.Contains(':') || platzhalter.Contains("Quantity("))
                {
                    continue;
                }

                var fenster = string.Join(" ", zeilen[Math.Max(0, i - 2)..(i + 1)]);
                if (fenster.Contains("== 1"))
                {
                    continue;
                }

                funde.Add($"{Path.GetFileName(datei)}:{i + 1} — „{treffer.Value.Trim()}“");
            }
        }

        Assert.True(funde.Count == 0,
            "Zahl vor einer Zeiteinheit, ohne Beugung — bei eins steht dort falsches Deutsch. "
            + "Hausform: GermanFormat.Tage/Tagen/Monate/Monaten/Jahre:\n  "
            + string.Join("\n  ", funde));
    }

    /// <summary>Sucht die Regel in allen Quelldateien und meldet jeden Fund mit Ort.</summary>
    private static void Pruefe(Regex regel, string was)
    {
        var funde = new List<string>();
        foreach (var datei in Quelldateien())
        {
            var zeilen = File.ReadAllLines(datei);
            for (var i = 0; i < zeilen.Length; i++)
            {
                var treffer = regel.Match(zeilen[i]);
                if (treffer.Success)
                {
                    funde.Add($"{Path.GetFileName(datei)}:{i + 1} — „{treffer.Value.Trim()}“");
                }
            }
        }

        Assert.True(funde.Count == 0, was + ":\n  " + string.Join("\n  ", funde));
    }

    /// <summary>Alle Quelldateien der Anwendung, ohne Bau- und Zwischenordner.</summary>
    /// <remarks>
    /// Die Untergrenze ist kein Schmuck: Griffe der Pfad ins Leere, fände die Prüfung
    /// nichts und bliebe für immer grün. Beim ersten Lauf zeigte genau das einen Pfadfehler.
    /// </remarks>
    private static List<string> Quelldateien()
    {
        var wurzel = Quelltext.Datei("src");
        var dateien = Directory.EnumerateFiles(wurzel, "*.*", SearchOption.AllDirectories)
            .Where(p => p.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)
                     || p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();

        Assert.True(dateien.Count > 100,
            $"Nur {dateien.Count} Quelldateien gefunden — der Pfad stimmt nicht, "
            + "und eine Prüfung, die nichts ansieht, schweigt immer.");

        return dateien;
    }
}
