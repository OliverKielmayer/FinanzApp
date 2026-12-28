using System.Text.RegularExpressions;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Jede Zielart, die sich auflösen lässt, muss sich auch finden lassen.
/// </summary>
/// <remarks>
/// <para><b>Warum es diese Prüfung gibt.</b> Die Objektsuche ist eine von Hand geführte Folge
/// von Schleifen, eine je Zielart, und sie lief neben der Wirklichkeit her. Das
/// Arbeitsverhältnis fehlte darin über Monate: verknüpfbar, beschriftbar, auflösbar — und
/// nicht zu finden. Bemerkt wurde es erst, als der erste Gehaltszettel abgelegt werden
/// sollte und sich an nichts hängen ließ.</para>
/// <para><b>Die Folge war nicht eine leere Liste, sondern eine falsche.</b> Der Arbeitgebername
/// steht auch auf jeder Gehaltsbuchung; die Suche bot also Buchungen an. Das sieht aus wie
/// eine Antwort und ist keine.</para>
/// <para><b>Was die Prüfung liest.</b> Den Quelltext beider Stellen, nicht eine dritte Liste —
/// eine dritte liefe genauso auseinander wie die beiden ersten. Wer eine Zielart in
/// <c>ResolveAsync</c> aufnimmt, muss sie danach entweder suchbar machen oder hier unten
/// begründen.</para>
/// </remarks>
public class ZielartenTests
{
    /// <summary>
    /// Was sich auflösen lässt und trotzdem nicht gesucht wird — mit dem Grund dafür.
    /// </summary>
    /// <remarks>
    /// Kein Ablagefach, sondern eine Begründungspflicht: Wer hier etwas einträgt, schreibt
    /// daneben, warum kein Beleg an dieser Art hängen soll. Steht kein Grund da, gehört die
    /// Art in die Suche und nicht in diese Liste.
    /// </remarks>
    private static readonly Dictionary<LinkTargetType, string> Ausgenommen = new()
    {
        [LinkTargetType.Document] =
            "Beleg an Beleg entsteht beim Korrigieren, nicht beim Suchen. Wer hier suchte, "
            + "bekäme die halbe Ablage als Objekte angeboten.",
    };

    [Fact]
    public void Jede_aufloesbare_Zielart_ist_auch_zu_finden()
    {
        var aufloesbar = Arten("ObjectLabelService.cs", "ResolveAsync");
        var suchbar = Arten("DocumentService.cs", "SearchAsync");

        // Griffe die Auslese nicht mehr — weil eine Methode umbenannt oder anders geschrieben
        // wurde —, fände sie nichts und die Prüfung wäre grün, ohne etwas geprüft zu haben.
        Assert.True(
            aufloesbar.Count > 10,
            $"Nur {aufloesbar.Count} auflösbare Zielarten gefunden — die Auslese greift nicht mehr.");

        Assert.True(
            suchbar.Count > 10,
            $"Nur {suchbar.Count} suchbare Zielarten gefunden — die Auslese greift nicht mehr.");

        var fehlen = aufloesbar.Except(suchbar).Except(Ausgenommen.Keys).Order().ToList();

        Assert.True(
            fehlen.Count == 0,
            $"Diese Zielarten lassen sich auflösen, aber nicht finden: {string.Join(", ", fehlen)}. "
            + "Entweder gehören sie in DocumentService.SearchAsync, oder mit einem Grund in "
            + "ZielartenTests.Ausgenommen.");
    }

    /// <summary>
    /// Die Ausnahmeliste nennt nur Arten, die es gibt und die wirklich fehlen.
    /// </summary>
    /// <remarks>
    /// Sonst stünde dort irgendwann eine Begründung für eine Lücke, die längst geschlossen
    /// ist — und die nächste echte Lücke fiele nicht auf, weil die Liste ohnehin voll aussieht.
    /// </remarks>
    [Fact]
    public void Die_Ausnahmeliste_traegt_keine_Leichen()
    {
        var aufloesbar = Arten("ObjectLabelService.cs", "ResolveAsync");
        var suchbar = Arten("DocumentService.cs", "SearchAsync");

        foreach (var (art, grund) in Ausgenommen)
        {
            Assert.True(
                aufloesbar.Contains(art),
                $"{art} steht als Ausnahme, lässt sich aber gar nicht auflösen.");

            Assert.False(
                suchbar.Contains(art),
                $"{art} steht als Ausnahme, ist aber längst suchbar — der Eintrag gehört raus.");

            Assert.False(string.IsNullOrWhiteSpace(grund));
        }
    }

    /// <summary>
    /// Jede suchbare Zielart lässt sich auch auflösen.
    /// </summary>
    /// <remarks>
    /// <para>Die Gegenrichtung, und sie wiegt schwerer: Eine Verknüpfung auf ein nicht
    /// auflösbares Ziel weist <c>DocumentService.LinkAsync</c> ab. Ein Treffer, den die Suche
    /// anbietet, ohne dass er sich anhängen ließe, ist kein halber Weg, sondern ein Weg, der
    /// sicher ins Leere führt.</para>
    /// <para>Genau das wäre am 28.12.2026 passiert: Die Vereinbarung zum Arbeitsverhältnis
    /// stand in der Suche, bevor sie sich auflösen ließ. Niemand hätte es gemerkt, solange
    /// die Tabelle leer ist — und der Erste, der eine Gehaltsänderung anlegt, wäre gegen die
    /// Meldung gelaufen, dass es sein eigenes Objekt nicht gibt.</para>
    /// </remarks>
    [Fact]
    public void Jede_suchbare_Zielart_laesst_sich_aufloesen()
    {
        var aufloesbar = Arten("ObjectLabelService.cs", "ResolveAsync");
        var suchbar = Arten("DocumentService.cs", "SearchAsync");

        var leer = suchbar.Except(aufloesbar).Order().ToList();

        Assert.True(
            leer.Count == 0,
            $"Diese Zielarten bietet die Suche an, ohne dass sie sich auflösen lassen: "
            + $"{string.Join(", ", leer)}. Anhängen würde mit „Das Ziel der Verknüpfung gibt "
            + "es nicht“ abgewiesen — sie gehören in ObjectLabelService.ResolveAsync.");
    }

    /// <summary>Die Zielarten, die eine Methode nennt.</summary>
    /// <remarks>
    /// Nur innerhalb der Methode, denn beide Dateien nennen anderswo weitere Arten —
    /// <c>ObjectLabelService</c> etwa in der Beschriftung und im Wegweiser. Über die ganze
    /// Datei gelesen sähen beide Seiten vollständig aus, und die Prüfung fände nie etwas.
    /// </remarks>
    private static IReadOnlySet<LinkTargetType> Arten(string datei, string methode)
    {
        var quelle = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Dienste", datei));
        var rumpf = Rumpf(quelle, methode);

        return Regex.Matches(rumpf, @"LinkTargetType\.(\w+)")
            .Select(t => Enum.Parse<LinkTargetType>(t.Groups[1].Value))
            .ToHashSet();
    }

    /// <summary>Der Rumpf einer Methode, über die geschweiften Klammern abgezählt.</summary>
    private static string Rumpf(string quelle, string methode)
    {
        var start = quelle.IndexOf(methode + "(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{methode} steht nicht im Quelltext.");

        var auf = quelle.IndexOf('{', start);
        Assert.True(auf >= 0, $"{methode} hat keinen Rumpf.");

        var tiefe = 0;

        for (var i = auf; i < quelle.Length; i++)
        {
            tiefe += quelle[i] switch { '{' => 1, '}' => -1, _ => 0 };

            if (tiefe == 0)
            {
                return quelle[auf..i];
            }
        }

        Assert.Fail($"Der Rumpf von {methode} hört nicht auf.");
        return string.Empty;
    }
}
