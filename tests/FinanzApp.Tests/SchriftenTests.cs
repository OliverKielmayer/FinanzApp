using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Schriften werden mitgeliefert, nicht geladen.
/// </summary>
/// <remarks>
/// <para>Bis zum 11.12.2026 holte <c>industry.css</c> Barlow bei jedem Start von
/// <c>fonts.googleapis.com</c>. Das hatte zwei Folgen: Ohne Internet startete die Anwendung in
/// der System-Schrift, und jeder Aufruf erzählte Google davon — auch der vom Handy aus dem
/// Wohnzimmer.</para>
/// <para><b>Warum das eine Prüfung braucht.</b> Ein <c>@import</c> ist eine Zeile, und sie
/// kommt beim nächsten Entwurf aus dem Design-Handoff von allein wieder mit: In
/// <c>docs/design-handoff-*</c> steht sie heute noch dutzendfach. Wer von dort kopiert, holt
/// sie sich zurück, und auffallen würde es niemandem — die Schrift sähe ja richtig aus.</para>
/// </remarks>
public sealed class SchriftenTests
{
    private static string Stilblatt(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", name));

    /// <summary>Die Startseite ohne ihre Kommentare.</summary>
    /// <remarks>
    /// Ein Kommentar darf benennen, was entfernt wurde — die erste Fassung dieser Prüfung fiel
    /// über den Satz „Hier standen zwei preconnect-Zeilen“. Gefragt ist nach Anweisungen, und
    /// ein Kommentar ist keine.
    /// </remarks>
    private static string Startseite()
    {
        var html = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Startseite", "index.html"));

        return Regex.Replace(html, "<!--.*?-->", string.Empty, RegexOptions.Singleline);
    }

    private static string Schriftordner()
        => Path.Combine(AppContext.BaseDirectory, "Schriften");

    /// <summary>
    /// Kein Stilblatt und keine Startseite ruft eine fremde Herkunft an.
    /// </summary>
    /// <remarks>
    /// Gefragt wird nach der <em>Herkunft</em> und nicht nach „google“: Ein Wechsel zu einem
    /// anderen Anbieter wäre derselbe Fehler mit einem anderen Namen, und eine Prüfung, die nur
    /// den heutigen Namen kennt, ginge daran vorbei.
    /// </remarks>
    [Theory]
    [InlineData("industry.css")]
    [InlineData("app.css")]
    public void Kein_Stilblatt_holt_etwas_von_aussen(string blatt)
    {
        var text = Stilblatt(blatt);

        // Nur echte Anweisungen, nicht die Erklärung daneben: Der Kommentar in industry.css
        // nennt den alten Import absichtlich beim Namen.
        var treffer = Regex.Matches(text, @"(?m)^\s*@import\s+url\(\s*['""]?https?:");

        Assert.Empty(treffer);
        Assert.DoesNotContain("src: url('http", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("src: url(\"http", text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Die Startseite verbindet sich mit niemandem vor.</summary>
    /// <remarks>
    /// <c>preconnect</c> und <c>dns-prefetch</c> sind der Vorbote eines Nachladens. Sie stehen
    /// zu lassen, nachdem das Nachladen weg ist, hieße den Namensdienst nach einer Adresse zu
    /// fragen, die niemand mehr aufruft.
    /// </remarks>
    [Fact]
    public void Die_Startseite_verbindet_sich_mit_niemandem_vor()
    {
        var html = Startseite();

        Assert.DoesNotContain("preconnect", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("dns-prefetch", html, StringComparison.OrdinalIgnoreCase);

        // Und nichts anderes holt sich etwas von außen. Eine Schrift wäre der naheliegendste
        // Rückfall, aber ein Skript oder ein Stilblatt von einem fremden Rechner ist derselbe
        // Handel: fremde Verfügbarkeit gegen eine gesparte Datei.
        Assert.DoesNotContain("https://", html, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Jede Schriftzusage im Stilblatt hat ihre Datei.
    /// </summary>
    /// <remarks>
    /// <para>Eine <c>@font-face</c>-Zeile auf eine fehlende Datei ist still: Der Browser nimmt
    /// die Ersatzschrift, und die Seite sieht nur ein bisschen anders aus. Genau deshalb fiele
    /// ein Vertipper im Dateinamen erst Monate später auf.</para>
    /// <para>Die Untergrenze steht dabei, weil eine Prüfung über null Zusagen schweigend grün
    /// wird — der Fall, in dem jemand den ganzen Block entfernt.</para>
    /// </remarks>
    [Fact]
    public void Jede_Schriftzusage_hat_ihre_Datei()
    {
        var zusagen = Regex.Matches(Stilblatt("industry.css"), @"src:\s*url\('([^']+)'\)")
            .Select(m => m.Groups[1].Value)
            .ToList();

        Assert.True(zusagen.Count >= 6, $"Nur {zusagen.Count} Schriftzusagen gefunden.");

        foreach (var pfad in zusagen)
        {
            var datei = Path.Combine(Schriftordner(), Path.GetFileName(pfad));
            Assert.True(File.Exists(datei), $"Die Zusage {pfad} hat keine Datei.");
        }
    }

    /// <summary>
    /// Was als Schrift ausgeliefert wird, ist auch eine.
    /// </summary>
    /// <remarks>
    /// Eine Fehlerseite des Servers, unter dem Namen der Schrift gespeichert, ist eine Datei
    /// mit plausibler Größe — und sie bestünde jede Prüfung, die nur nach Vorhandensein fragt.
    /// <c>wOF2</c> stehen als erste vier Zeichen in jeder woff2-Datei.
    /// </remarks>
    [Fact]
    public void Jede_mitgelieferte_Schrift_ist_eine_woff2()
    {
        var dateien = Directory.GetFiles(Schriftordner(), "*.woff2");

        Assert.NotEmpty(dateien);

        foreach (var datei in dateien)
        {
            var kopf = new byte[4];
            using (var strom = File.OpenRead(datei))
            {
                Assert.Equal(4, strom.Read(kopf, 0, 4));
            }

            Assert.Equal("wOF2", System.Text.Encoding.ASCII.GetString(kopf));
        }
    }

    /// <summary>
    /// Die Lizenz geht mit.
    /// </summary>
    /// <remarks>
    /// Barlow steht unter der SIL Open Font License. Sie erlaubt das Weitergeben ausdrücklich
    /// und verlangt dafür, dass ihr Text dabeiliegt. Eine Schriftdatei ohne ihn weiterzugeben
    /// ist der einzige Weg, bei dem dieses Vorhaben etwas verletzt — und man sieht es der
    /// Anwendung nicht an.
    /// </remarks>
    [Fact]
    public void Die_Lizenz_liegt_bei_den_Schriften()
    {
        var lizenz = Path.Combine(Schriftordner(), "OFL.txt");

        Assert.True(File.Exists(lizenz), "Keine OFL.txt neben den Schriften.");
        Assert.Contains("SIL OPEN FONT LICENSE", File.ReadAllText(lizenz));
    }
}
