using System.Text.RegularExpressions;
using System.Xml.Linq;
using FinanzApp.Client.Navigation;

namespace FinanzApp.Tests;

/// <summary>
/// Jeder erreichbare Bereich hat ein Sinnbild, und jedes folgt der Schrift.
/// </summary>
/// <remarks>
/// Der Fehler, der hier droht, macht keinen Lärm: Ein neuer Bereich kommt in den
/// ScreenCatalog, niemand zeichnet ihn, und in der Navigation klafft eine Lücke, die nur
/// auffällt, wenn man hinsieht — und zwar im richtigen Fenster, denn die untere Leiste
/// erscheint erst unterhalb von Tabletbreite.
/// </remarks>
public sealed class SinnbildTests
{
    private static string Bildschirm(string datei)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Bildschirme", datei));

    private static string Stilblatt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

    /// <summary>Jeder Bereich der Seitenleiste ist gezeichnet.</summary>
    [Fact]
    public void Jeder_Bereich_der_Seitenleiste_hat_ein_Sinnbild()
    {
        var bereiche = ScreenCatalog.NavGroups.SelectMany(g => g.Item3).ToArray();
        Assert.True(bereiche.Length >= 15, $"Nur {bereiche.Length} Bereiche — das ist zu wenig.");

        var ohne = bereiche.Where(s => NavIcons.Fuer(s.Route) is null).Select(s => s.Title).ToArray();
        Assert.True(ohne.Length == 0, $"Ohne Sinnbild: {string.Join(", ", ohne)}");
    }

    /// <summary>Jede Zelle der unteren Leiste ist gezeichnet — auch die, die kein Bildschirm ist.</summary>
    [Fact]
    public void Jede_Zelle_der_unteren_Leiste_hat_ein_Sinnbild()
    {
        var zellen = ScreenCatalog.Tabs;
        Assert.True(zellen.Count >= 5, $"Nur {zellen.Count} Zellen.");

        var ohne = zellen.Where(s => NavIcons.Fuer(s.Route) is null).Select(s => s.TabLabel).ToArray();
        Assert.True(ohne.Length == 0, $"Ohne Sinnbild: {string.Join(", ", ohne)}");
    }

    /// <summary>Kein Sinnbild liegt für eine Route herum, die es nicht gibt.</summary>
    /// <remarks>
    /// Eine Zeichnung ohne Bereich wird nie gezeigt und nie bemerkt — sie bleibt liegen,
    /// wenn ein Bildschirm umzieht oder verschwindet, und niemand räumt sie weg.
    /// </remarks>
    [Fact]
    public void Kein_Sinnbild_ohne_Bereich()
    {
        var erreichbar = ScreenCatalog.All.Select(s => s.Route)
            .Concat(ScreenCatalog.Tabs.Select(s => s.Route))
            .ToHashSet(StringComparer.Ordinal);

        var verwaist = NavIcons.Alle.Keys.Where(r => !erreichbar.Contains(r)).ToArray();
        Assert.True(verwaist.Length == 0, $"Ohne Bereich: {string.Join(", ", verwaist)}");
    }

    /// <summary>Kein Sinnbild nennt eine Farbe.</summary>
    /// <remarks>
    /// Das ist die Eigenschaft, aus der alles folgt: Weil keine Zeichnung eine Farbe nennt,
    /// erbt jede die der Schrift daneben — grau im Ruhezustand, im Akzent, sobald die Zeile
    /// gilt, und im neuen Farbton, sobald der Nutzer ihn wechselt. Ein einziges
    /// <c>stroke="#333"</c> bliebe für immer grau, in jedem Ton und in beiden Modi.
    /// </remarks>
    [Theory]
    [MemberData(nameof(JedesSinnbild))]
    public void Kein_Sinnbild_nennt_eine_Farbe(string route, string zeichnung)
    {
        foreach (var verboten in new[] { "fill=", "stroke=", "style=", "color", "#" })
        {
            Assert.False(zeichnung.Contains(verboten, StringComparison.OrdinalIgnoreCase),
                $"{route} nennt „{verboten}“ — damit folgt es der Schrift nicht mehr.");
        }
    }

    /// <summary>Jede Zeichnung ist wohlgeformt und besteht nur aus Strich und Kreis.</summary>
    /// <remarks>
    /// Die Zeichnungen werden als rohe Auszeichnung eingesetzt. Eine zerrissene zerreißt
    /// damit die Seite, und zwar ohne dass der Bau etwas meldete — Auszeichnung in einer
    /// Zeichenkette wird nicht übersetzt.
    /// </remarks>
    [Theory]
    [MemberData(nameof(JedesSinnbild))]
    public void Jede_Zeichnung_ist_wohlgeformt(string route, string zeichnung)
    {
        var baum = XDocument.Parse($"<svg>{zeichnung}</svg>");
        var teile = baum.Root!.Elements().ToArray();

        Assert.True(teile.Length > 0, $"{route} ist leer.");

        foreach (var teil in teile)
        {
            Assert.True(teil.Name.LocalName is "path" or "circle",
                $"{route} enthält „{teil.Name.LocalName}“.");
        }
    }

    /// <summary>Jeder Kreis liegt ganz im Raster.</summary>
    /// <remarks>
    /// Was über den Rand des viewBox ragt, wird abgeschnitten. Bei Kreisen lässt sich das
    /// ausrechnen; bei Pfaden nicht ohne Weiteres, die sind am Bildschirm vermessen.
    /// </remarks>
    [Theory]
    [MemberData(nameof(JedesSinnbild))]
    public void Jeder_Kreis_liegt_im_Raster(string route, string zeichnung)
    {
        foreach (var kreis in XDocument.Parse($"<svg>{zeichnung}</svg>")
                     .Root!.Elements().Where(e => e.Name.LocalName == "circle"))
        {
            double Wert(string name) => double.Parse(kreis.Attribute(name)!.Value,
                System.Globalization.CultureInfo.InvariantCulture);

            var (x, y, r) = (Wert("cx"), Wert("cy"), Wert("r"));

            Assert.True(x - r >= 0 && y - r >= 0 && x + r <= 24 && y + r <= 24,
                $"{route}: Kreis um ({x}|{y}) mit Radius {r} ragt aus dem Raster.");
        }
    }

    /// <summary>Beide Navigationen zeigen die Sinnbilder wirklich an.</summary>
    /// <remarks>
    /// Ein vollständiger Satz Zeichnungen, den niemand einsetzt, besteht jede Prüfung oben
    /// und ist am Bildschirm nicht zu sehen. Genau das ist hier schon einmal passiert, an
    /// anderer Stelle: ein Feld, das kein Schreiber füllte.
    /// </remarks>
    [Theory]
    [InlineData("Layout/TabBar.razor")]
    [InlineData("Layout/SideNav.razor")]
    public void Die_Navigation_setzt_die_Sinnbilder_ein(string datei)
        => Assert.Contains("<NavIcon Route=\"@", Bildschirm(datei.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>Das Bauteil holt die Zeichnung aus dem Satz und erfindet sie nicht.</summary>
    [Fact]
    public void Das_Bauteil_holt_die_Zeichnung_aus_dem_Satz()
    {
        var teil = Bildschirm(Path.Combine("Components", "NavIcon.razor"));

        Assert.Contains("NavIcons.Fuer(Route)", teil);
        Assert.Contains("stroke=\"currentColor\"", teil);
        Assert.Contains("aria-hidden=\"true\"", teil);
    }

    /// <summary>Vom Markenbalken ist nichts übrig.</summary>
    /// <remarks>
    /// Der Balken ist durch das Sinnbild ersetzt worden. Bliebe seine Regel im Stilblatt
    /// stehen, wäre sie totes Gewicht; bliebe sie in der Auszeichnung, stünde ein leerer
    /// Kasten über jeder Beschriftung.
    /// </remarks>
    [Fact]
    public void Vom_Markenbalken_ist_nichts_uebrig()
    {
        Assert.DoesNotContain("tabbar-mark", Stilblatt());
        Assert.DoesNotContain("tabbar-mark",
            Bildschirm(Path.Combine("Layout", "TabBar.razor")));
    }

    public static TheoryData<string, string> JedesSinnbild()
    {
        var daten = new TheoryData<string, string>();

        foreach (var (route, zeichnung) in NavIcons.Alle)
        {
            daten.Add(route, zeichnung);
        }

        return daten;
    }
}
