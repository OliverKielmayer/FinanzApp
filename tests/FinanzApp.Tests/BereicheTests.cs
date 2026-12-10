using FinanzApp.Client.Navigation;

namespace FinanzApp.Tests;

/// <summary>
/// Die Zusagen der Navigation — sieben Bereiche, sechs Zellen.
/// </summary>
/// <remarks>
/// <para>Vor dem Umbau zum Privaten Büro deckten zwei Prüfungen die ganze Navigation ab, und
/// eine davon hing an einer Navigationsgruppe, die es seither nicht mehr gibt. Ein Katalog, den
/// niemand prüft, zerfällt still: Ein Tippfehler in einem Pfad fällt auf das Dashboard zurück,
/// ein leerer Bereich erscheint als Überschrift ohne Inhalt, und beides sieht man erst, wenn man
/// mit dem Telefon davorsteht.</para>
/// <para>Alle Prüfungen hier sind reine Katalogprüfungen: keine Datenbank, kein Browser.</para>
/// </remarks>
public sealed class BereicheTests
{
    /// <summary>
    /// Jeder Pfad im Katalog hat eine Seite, die ihn bedient.
    /// </summary>
    /// <remarks>
    /// <para><b>Der erste Anlauf prüfte den Katalog gegen sich selbst</b> — ob
    /// <c>Resolve(pfad)</c> wieder denselben Bildschirm liefert. Bei der Eichung blieb er grün:
    /// Ein vertippter Pfad ändert beide Seiten des Vergleichs zugleich, <c>Resolve</c> findet ihn
    /// weiterhin, und die Prüfung bestätigt nur, dass der Katalog mit sich einig ist. Das ist er
    /// immer.</para>
    /// <para>Was zählt, ist die Seite dahinter. Ein Pfad ohne <c>@page</c> fällt in
    /// <c>Resolve</c> still auf das Dashboard zurück: Die Zelle oder der Eintrag im Blatt sieht
    /// aus wie ein Ziel, landet aber auf der Übersicht — ohne Fehler, ohne Hinweis.</para>
    /// <para>Pfade wie <c>/bearbeiten</c> haben selbst keine Seite, sondern nur Unterseiten mit
    /// Kennung (<c>/bearbeiten/{Type}/{Id}</c>). Sie zählen als bedient: Der Katalog führt sie,
    /// damit eine Unterseite ihren Titel und ihren Zurück-Schalter bekommt.</para>
    /// </remarks>
    [Fact]
    public void Jeder_Pfad_hat_eine_Seite()
    {
        var seiten = Seitenpfade();

        // Eine Prüfung, die keine Seiten findet, würde alles durchwinken.
        Assert.True(seiten.Count > 40, $"Nur {seiten.Count} Seiten gefunden — Spiegelung kaputt?");

        var ohneSeite = ScreenCatalog.All
            .Where(s => s.Route.StartsWith('/'))
            .Where(s => !seiten.Any(p =>
                p == s.Route || p.StartsWith(s.Route + "/", StringComparison.Ordinal)))
            .Select(s => $"{s.Title} → {s.Route}")
            .ToList();

        Assert.True(ohneSeite.Count == 0,
            "Diese Katalogeinträge haben keine Seite: " + string.Join(", ", ohneSeite));
    }

    /// <summary>Die Pfade aller <c>@page</c>-Zeilen, wie sie im Quelltext stehen.</summary>
    private static List<string> Seitenpfade()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");

        return Directory.EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories)
            .SelectMany(d => System.Text.RegularExpressions.Regex.Matches(
                File.ReadAllText(d), @"(?m)^@page\s+""([^""]+)""")
                .Select(m => m.Groups[1].Value))
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// Genau eine Zelle ist eine Aktion, und sie steht am Ende.
    /// </summary>
    /// <remarks>
    /// Die Bereiche-Zelle öffnet ein Blatt, statt zu navigieren. Stünde sie in der Mitte, läge
    /// zwischen zwei Zielen ein Ding, das kein Ziel ist; stünde sie zweimal da, hätte jemand
    /// eine zweite Aktion eingeführt, ohne die Leiste zu bedenken.
    /// </remarks>
    [Fact]
    public void Genau_eine_Zelle_ist_eine_Aktion_und_steht_am_Ende()
    {
        var aktionen = ScreenCatalog.Tabs.Where(t => t.IsAction).ToList();

        Assert.Single(aktionen);
        Assert.Same(aktionen[0], ScreenCatalog.Tabs[^1]);

        // Ein Pfad, der nicht mit „/“ beginnt, kann von Resolve nie getroffen werden.
        Assert.False(aktionen[0].Route.StartsWith('/'),
            $"Der Pfad „{aktionen[0].Route}“ der Aktionszelle sieht aus wie ein Ziel.");
    }

    /// <summary>
    /// Kein Bereich steht leer in der Navigation.
    /// </summary>
    /// <remarks>
    /// Seitennavigation und Bereiche-Blatt zeichnen je Gruppe eine Überschrift. Eine Gruppe ohne
    /// Bildschirm ergäbe dort eine Überschrift über nichts — im Blatt ist sie deshalb unterdrückt,
    /// aber das ist eine Notbremse und keine Ordnung.
    /// </remarks>
    [Fact]
    public void Kein_Bereich_steht_leer()
    {
        var leer = ScreenCatalog.NavGroups
            .Where(g => g.Screens.Count == 0)
            .Select(g => g.Label)
            .ToList();

        Assert.True(leer.Count == 0, "Diese Bereiche haben keinen Bildschirm: " + string.Join(", ", leer));
    }

    /// <summary>
    /// Jeder Bereich, den es gibt, steht auch in der Navigation.
    /// </summary>
    /// <remarks>
    /// Ein neuer Wert im <c>NavGroup</c>-Enum, den niemand in <c>NavGroups</c> nachträgt, wäre
    /// ein Bereich, dessen Bildschirme nirgends auftauchen — weder in der Spalte am Schreibtisch
    /// noch im Blatt am Telefon. Sie wären nur noch über einen direkten Pfad erreichbar.
    /// </remarks>
    [Fact]
    public void Jeder_Bereich_steht_in_der_Navigation()
    {
        var aufgefuehrt = ScreenCatalog.NavGroups.Select(g => g.Group).ToHashSet();
        var fehlend = Enum.GetValues<NavGroup>().Where(g => !aufgefuehrt.Contains(g)).ToList();

        Assert.True(fehlend.Count == 0,
            "Diese Bereiche fehlen in der Navigation: " + string.Join(", ", fehlend));
    }

    /// <summary>
    /// Jede Objektklasse hängt in einem Bereich.
    /// </summary>
    /// <remarks>
    /// Die Klassen des Bestands sind seit dem Umbau über Finanzen, Absicherung und Objekte
    /// verteilt. Eine Klasse ohne Bereich stünde in keiner Spalte und in keinem Blatt — erreichbar
    /// nur noch über den Klassenfilter der Bestandsliste.
    /// </remarks>
    [Fact]
    public void Jede_Objektklasse_haengt_in_einem_Bereich()
    {
        var heimatlos = ScreenCatalog.HoldingClasses
            .Where(s => s.Group is null)
            .Select(s => s.Title)
            .ToList();

        Assert.True(heimatlos.Count == 0,
            "Diese Objektklassen stehen in keinem Bereich: " + string.Join(", ", heimatlos));
    }

    /// <summary>
    /// Die Beschriftungen der Leiste bleiben kurz genug für sechs Zellen.
    /// </summary>
    /// <remarks>
    /// <para><b>Was hier wirklich gilt, ist eine Messung und keine Zeichenzahl.</b> Bei 375 Pixeln
    /// Fensterbreite — dem schmalsten gebräuchlichen Telefon — bleiben mit sechs Zellen und zwei
    /// Pixeln Polster je 58 Pixel für die Beschriftung. „Vorgänge“ braucht in der Schrift der
    /// Leiste 55 davon; „Posteingang“ bräuchte 72 und passt deshalb nicht, weshalb die Zelle
    /// „Eingang“ heißt.</para>
    /// <para>Eine Zeichenzahl ist dafür nur ein Stellvertreter: Breite Zeichen zählen wie schmale.
    /// Sie hält aber fest, was gemessen wurde, und fängt den naheliegenden Fehler — jemand
    /// schreibt die Zelle wieder auf „Posteingang“ aus, weil es vollständiger klingt. Wer die
    /// Grenze anhebt, muss neu messen; dafür steht sie hier.</para>
    /// <para>Acht und nicht neun: Das längste heutige Wort hat acht Zeichen, und schon
    /// „Dokumente“ mit neun bräuchte zweiundsechzig Pixel. Eine Grenze, die das durchließe,
    /// würde genau den Fall verpassen, für den sie da ist.</para>
    /// </remarks>
    [Fact]
    public void Die_Beschriftungen_bleiben_kurz_genug()
    {
        const int grenze = 8;

        var zuLang = ScreenCatalog.Tabs
            .Where(t => t.TabLabel!.Length > grenze)
            .Select(t => $"{t.TabLabel} ({t.TabLabel!.Length})")
            .ToList();

        Assert.True(zuLang.Count == 0,
            $"Diese Beschriftungen überschreiten {grenze} Zeichen und wurden nicht neu gemessen: "
            + string.Join(", ", zuLang));
    }
}
