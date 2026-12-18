using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Pfadauflösung relativ ↔ absolut, fehlende Datei und der Ausbruchsversuch aus dem
/// Dokumentordner. Der gespeicherte Pfad ist eine Eingabe wie jede andere.
/// </summary>
public sealed class DocumentPathTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Relativer_Pfad_wird_unter_der_Wurzel_aufgeloest()
    {
        var paths = TestDatabase.PathService(root);

        var resolved = paths.Resolve("Versicherungen/Hausrat/Schein.pdf");

        Assert.NotNull(resolved);
        Assert.StartsWith(paths.Root, resolved, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("Schein.pdf", resolved, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("../geheim.txt")]
    [InlineData("Wohnen/../../geheim.txt")]
    [InlineData("Wohnen/../../../Windows/win.ini")]
    public void Ausbruch_aus_dem_Dokumentordner_wird_abgewiesen(string attempt)
    {
        var paths = TestDatabase.PathService(root);

        Assert.Null(paths.Resolve(attempt));
    }

    [Fact]
    public void Absoluter_Pfad_wird_abgewiesen()
    {
        var paths = TestDatabase.PathService(root);

        Assert.Null(paths.Resolve(Path.Combine(Path.GetTempPath(), "fremd.pdf")));
    }

    [Fact]
    public void Fehlende_Datei_meldet_sich_als_nicht_vorhanden()
    {
        var paths = TestDatabase.PathService(root);

        Assert.False(paths.Exists("Arbeit/Lohn/2026/Lohn_07_2026.pdf"));
    }

    [Fact]
    public async Task Abgelegte_Datei_liegt_im_Bereichsordner_und_wird_gefunden()
    {
        var paths = TestDatabase.PathService(root);
        using var content = new MemoryStream("Inhalt"u8.ToArray());

        var relative = await paths.StoreAsync(content, DocumentArea.Insurance, "Police 2026.pdf");

        Assert.StartsWith("Versicherungen/", relative, StringComparison.Ordinal);
        Assert.True(paths.Exists(relative));
    }

    [Fact]
    public async Task Gleicher_Dateiname_ueberschreibt_nicht()
    {
        var paths = TestDatabase.PathService(root);

        using var first = new MemoryStream("eins"u8.ToArray());
        var a = await paths.StoreAsync(first, DocumentArea.Health, "Rechnung.pdf");

        using var second = new MemoryStream("zwei"u8.ToArray());
        var b = await paths.StoreAsync(second, DocumentArea.Health, "Rechnung.pdf");

        Assert.NotEqual(a, b);
        Assert.True(paths.Exists(a));
        Assert.True(paths.Exists(b));
    }

    [Theory]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("Lohn Juli.pdf", "Lohn_Juli.pdf")]
    [InlineData("Rückkauf ößü.pdf", "Rueckkauf_oessue.pdf")]
    public void Dateiname_wird_entschaerft(string input, string expected)
        => Assert.Equal(expected, FinanzApp.Api.Infrastructure.DocumentPathService.Sanitize(input));

    // -- Keine Vorlage nennt ihren eigenen Bereich -----------------------------------------

    /// <summary>
    /// <b>Der Bereichsordner steht genau einmal im Pfad.</b>
    /// </summary>
    /// <remarks>
    /// <para>Die Ablage setzt ihn selbst davor: <c>StoreAsync</c> baut
    /// <c>FolderFor(area) + "/" + subFolder</c>. Nennt die Vorlage ihn noch einmal, entsteht
    /// <c>Wohnen/Wohnen/Strom</c> - und daneben waechst frueher oder spaeter ein zweiter
    /// Ordner <c>Wohnen/Strom</c> aus einem anderen Weg. Dieselbe Sache liegt dann an zwei
    /// Stellen, und wer im Dateimanager sucht, findet die Haelfte.</para>
    /// <para><b>Ueber alle Arten und nicht ueber die drei, die es betraf.</b> Drei
    /// Stromvorlagen trugen den Fehler, die uebrigen nicht; eine Pruefung, die nur sie
    /// nennt, faengt die naechste nicht. Diese hier faellt bei jeder neuen Art, die den
    /// eigenen Bereich voranstellt - auch wenn niemand mehr an diesen Tag denkt.</para>
    /// </remarks>
    [Fact]
    public void Keine_Ordnervorlage_stellt_den_eigenen_Bereich_voran()
    {
        var fehler = DocumentKindLibrary.All
            .Where(art => art.FolderTemplate.Split('/')[0]
                == FinanzApp.Api.Infrastructure.DocumentPathService.FolderFor(art.Area))
            .Select(art => $"{art.Key}: {art.FolderTemplate}")
            .ToList();

        Assert.True(
            fehler.Count == 0,
            "Die Ablage setzt den Bereichsordner selbst davor. Diese Vorlagen nennen ihn "
            + "noch einmal und legen damit eine Ebene zu tief ab:\n  "
            + string.Join("\n  ", fehler));
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
