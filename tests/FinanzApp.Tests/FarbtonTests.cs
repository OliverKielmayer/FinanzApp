using System.Globalization;
using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Jeder wählbare Farbton ist in beiden Modi lesbar — und drei Listen bleiben einig.
/// </summary>
/// <remarks>
/// <para>Die Töne stehen an drei Stellen: als Block im Stilblatt, in der Liste des Skripts
/// in <c>index.html</c>, das <c>data-accent</c> vor dem ersten Bild setzt, und als Schalter
/// auf der Einstellungsseite. Läuft eine davon weg, merkt es niemand: Ein Ton ohne Block
/// setzt ein Merkmal, zu dem es keine Farben gibt — die Seite bleibt violett. Ein Ton, den
/// das Skript nicht kennt, fällt stumm auf Violett zurück. Ein Ton ohne Schalter ist
/// gebaut und unerreichbar.</para>
/// <para><b>Warum nachgerechnet und nicht nachgesehen wird.</b> Die Werte sind erzeugt, und
/// zwar so, dass jede Stufe die Leuchtdichte der ursprünglichen trifft. Das ist der Grund,
/// warum alle Töne dieselben Kontraste erreichen. Wer später einen Ton von Hand einträgt —
/// aus einem Entwurf abgeschrieben, nach Augenmaß gewählt — bricht diese Eigenschaft, ohne
/// dass es am Bildschirm auffiele: Zu wenig Kontrast sieht aus wie Geschmack.</para>
/// </remarks>
public sealed class FarbtonTests
{
    private const double FuerText = 4.5;
    private const double FuerFlaeche = 3.0;

    private static string Industry()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "industry.css"));

    private static string Startseite()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Startseite", "index.html"));

    private static string Einstellungen()
        => File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "Settings.razor"));

    /// <summary>Die Namen, zu denen es im Stilblatt einen hellen Block gibt.</summary>
    private static string[] ImStilblatt()
        => Regex.Matches(Industry(), @"(?m)^\[data-accent=""([a-z]+)""\] \{")
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

    /// <summary>Die Farbtöne eines Blocks, nach Token.</summary>
    private static Dictionary<string, string> Block(string waehler)
    {
        var m = Regex.Match(
            Industry(), "(?m)^" + Regex.Escape(waehler) + @"[^{]*\{(.*?)^\}", RegexOptions.Singleline);

        Assert.True(m.Success, $"Kein Block für {waehler}.");

        return Regex.Matches(m.Groups[1].Value, @"^\s*(--[a-z0-9-]+):\s*(#[0-9a-f]{6});", RegexOptions.Multiline)
            .ToDictionary(t => t.Groups[1].Value, t => t.Groups[2].Value, StringComparer.Ordinal);
    }

    private static double Leuchtdichte(string farbe)
    {
        static double Kanal(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

        var teile = Enumerable.Range(0, 3)
            .Select(i => int.Parse(farbe.Substring(1 + i * 2, 2), NumberStyles.HexNumber,
                                   CultureInfo.InvariantCulture) / 255.0)
            .ToArray();

        return (0.2126 * Kanal(teile[0])) + (0.7152 * Kanal(teile[1])) + (0.0722 * Kanal(teile[2]));
    }

    private static double Kontrast(string a, string b)
    {
        var (la, lb) = (Leuchtdichte(a), Leuchtdichte(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Es gibt überhaupt Töne, und sie heißen in allen drei Listen gleich.</summary>
    /// <remarks>
    /// Die Untergrenze steht, weil jede Prüfung über einer leeren Liste schweigend grün
    /// wird — und genau das wäre der Fall, wenn jemand die Blöcke entfernte.
    /// </remarks>
    [Fact]
    public void Stilblatt_Skript_und_Einstellungen_kennen_dieselben_Toene()
    {
        var imBlatt = ImStilblatt();
        Assert.True(imBlatt.Length >= 5, $"Nur {imBlatt.Length} Farbtöne im Stilblatt.");

        var imSkript = Regex.Match(Startseite(), @"var BEKANNT = \[(.*?)\];", RegexOptions.Singleline);
        Assert.True(imSkript.Success, "Keine Liste der bekannten Töne im Skript.");

        var ausSkript = Regex.Matches(imSkript.Groups[1].Value, @"'([a-z]+)'")
            .Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal).ToArray();

        var ausWahl = Regex.Matches(Einstellungen(), @"new\(""([a-z]+)"", ""[^""]+""\),")
            .Select(m => m.Groups[1].Value)
            .Where(w => imBlatt.Contains(w) || ausSkript.Contains(w))
            .Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(imBlatt, ausSkript);
        Assert.Equal(imBlatt, ausWahl);
    }

    /// <summary>Jeder Ton ist in beiden Modi vollständig — und keiner fehlt halb.</summary>
    /// <remarks>
    /// Ein Ton, der nur den hellen Block hat, sieht im Hellmodus richtig aus und bleibt im
    /// Dunkelmodus violett. Das ist kein Fehler, den man beim Bauen bemerkt: Man schaut in
    /// dem Modus nach, in dem man gerade arbeitet.
    /// </remarks>
    [Fact]
    public void Jeder_Ton_steht_in_beiden_Modi_vollstaendig()
    {
        // Nicht nach "accent-2" filtern: Das steckt auch in --color-accent-200. Die zweite
        // Rampe heisst --color-accent-2 und --color-accent-2-NNN, also mit Strich dahinter.
        var sollen = Block(":root").Keys
            .Where(k => k.StartsWith("--color-accent", StringComparison.Ordinal))
            .Where(k => k != "--color-accent-2"
                        && !k.StartsWith("--color-accent-2-", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).ToArray();

        Assert.True(sollen.Length >= 12, $"Nur {sollen.Length} Akzent-Token im Grundblock.");

        foreach (var ton in ImStilblatt())
        {
            Assert.Equal(sollen, Block($@"[data-accent=""{ton}""]").Keys.Order(StringComparer.Ordinal));
            Assert.Equal(sollen, Block($@"[data-theme=""dark""][data-accent=""{ton}""]")
                .Keys.Order(StringComparer.Ordinal));
        }
    }

    /// <summary>Auf jedem Ton ist Schrift lesbar, in beiden Modi.</summary>
    /// <remarks>
    /// Geprüft wird das Paar, das die Schaltfläche wirklich bildet: der Akzent als Fläche
    /// und der Grundton des Modus als Schrift darauf. Dazu die Töne unter dem Finger und
    /// beim Druck — eine Rückmeldung, die man nicht mehr lesen kann, ist keine.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Auf_jedem_Ton_ist_Schrift_lesbar(bool dunkel)
    {
        var grund = Block(dunkel ? @":root[data-theme=""dark""]" : ":root")["--color-bg"];

        foreach (var ton in ImStilblatt())
        {
            var block = Block(dunkel
                ? $@"[data-theme=""dark""][data-accent=""{ton}""]"
                : $@"[data-accent=""{ton}""]");

            foreach (var welcher in new[] { "--color-accent", "--color-accent-hover", "--color-accent-active" })
            {
                var k = Kontrast(block[welcher], grund);
                Assert.True(k >= FuerText,
                    $"{ton} {(dunkel ? "dunkel" : "hell")} {welcher}: {k:F2} statt {FuerText}.");
            }
        }
    }

    /// <summary>Jeder Ton hebt sich als Fläche vom Grund ab.</summary>
    /// <remarks>
    /// Eine Schaltfläche, die man nur am Text erkennt, ist keine. Für Flächen ohne Text
    /// liegt die Schwelle niedriger als für Schrift.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Jeder_Ton_hebt_sich_vom_Grund_ab(bool dunkel)
    {
        var grund = Block(dunkel ? @":root[data-theme=""dark""]" : ":root")["--color-bg"];

        foreach (var ton in ImStilblatt())
        {
            var akzent = Block(dunkel
                ? $@"[data-theme=""dark""][data-accent=""{ton}""]"
                : $@"[data-accent=""{ton}""]")["--color-accent"];

            var k = Kontrast(akzent, grund);
            Assert.True(k >= FuerFlaeche,
                $"{ton} {(dunkel ? "dunkel" : "hell")}: {k:F2} statt {FuerFlaeche}.");
        }
    }

    /// <summary>
    /// Jede Stufe trägt in jedem Ton dasselbe Gewicht.
    /// </summary>
    /// <remarks>
    /// Das ist die Eigenschaft, aus der alles andere folgt: Weil jede Stufe die Leuchtdichte
    /// derselben Stufe im Grundblock trifft, stimmen die Kontraste von selbst — an allen
    /// Stellen, die eine Rampenstufe lesen, und nicht nur an den hier einzeln geprüften.
    /// Ein von Hand nachgetragener Ton verlöre genau das.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Jede_Stufe_traegt_in_jedem_Ton_dasselbe_Gewicht(bool dunkel)
    {
        var grund = Block(dunkel ? @":root[data-theme=""dark""]" : ":root");

        foreach (var ton in ImStilblatt())
        {
            var block = Block(dunkel
                ? $@"[data-theme=""dark""][data-accent=""{ton}""]"
                : $@"[data-accent=""{ton}""]");

            foreach (var stufe in Enumerable.Range(1, 9).Select(i => $"--color-accent-{i}00"))
            {
                var ab = Math.Abs(Leuchtdichte(block[stufe]) - Leuchtdichte(grund[stufe]));
                Assert.True(ab < 0.01,
                    $"{ton} {(dunkel ? "dunkel" : "hell")} {stufe}: Helligkeit weicht um {ab:F4} ab.");
            }
        }
    }

    /// <summary>
    /// Finger- und Druckton sind keine freie Wahl, sondern die naechsten Stufen der Rampe.
    /// </summary>
    /// <remarks>
    /// <para>Der Eichlauf fand hier ein Loch: Ein von Hand eingetragener Fingerton bestand
    /// die Kontrastpruefung, weil er zufaellig hell genug war — er passte nur nicht mehr zu
    /// seiner Rampe. Das faellt am Bildschirm nicht auf und wandert von da an durch jeden
    /// neuen Ton, der vom alten abgeschrieben wird.</para>
    /// <para>Auf welcher Stufe der Akzent sitzt, steht hier bewusst nicht: Im Hellen ist es
    /// eine andere als im Dunkeln, weil der Akzent dort dunkle Schrift traegt und deshalb
    /// hell sein muss. Gesucht wird die Stufe, gepruefft wird der Abstand.</para>
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Finger_und_Druckton_sind_die_naechsten_Stufen(bool dunkel)
    {
        foreach (var ton in ImStilblatt())
        {
            var block = Block(dunkel
                ? $@"[data-theme=""dark""][data-accent=""{ton}""]"
                : $@"[data-accent=""{ton}""]");

            var stufe = Enumerable.Range(1, 7)
                .Select(i => i * 100)
                .FirstOrDefault(s => block[$"--color-accent-{s}"] == block["--color-accent"]);

            Assert.True(stufe > 0,
                $"{ton} {(dunkel ? "dunkel" : "hell")}: Der Akzent sitzt auf keiner Rampenstufe.");

            Assert.Equal(block[$"--color-accent-{stufe + 100}"], block["--color-accent-hover"]);
            Assert.Equal(block[$"--color-accent-{stufe + 200}"], block["--color-accent-active"]);
        }
    }

    /// <summary>Violett ist kein Sonderfall.</summary>
    /// <remarks>
    /// Ohne Eintrag im Speicher setzt das Skript trotzdem ein Merkmal. Wichen die Werte
    /// voneinander ab, spränge die Farbe beim ausdrücklichen Wählen von Violett — ein
    /// Unterschied von einem Zahlenwert reichte dafür schon einmal.
    /// </remarks>
    [Theory]
    [InlineData(":root", @"[data-accent=""violett""]")]
    [InlineData(@":root[data-theme=""dark""]", @"[data-theme=""dark""][data-accent=""violett""]")]
    public void Der_Grundblock_traegt_genau_Violett(string grundblock, string tonblock)
    {
        var grund = Block(grundblock);

        foreach (var (token, wert) in Block(tonblock))
        {
            Assert.True(grund.TryGetValue(token, out var da), $"{grundblock} kennt {token} nicht.");
            Assert.Equal(wert, da);
        }
    }
}
