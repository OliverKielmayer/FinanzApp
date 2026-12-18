using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Einen Beleg dorthin legen, wo die Vorlage seiner Belegart ihn haben will.
/// </summary>
/// <remarks>
/// <para><b>Wofür das gebraucht wird.</b> Die Vorlage gilt beim Einliefern. Ändert sie sich
/// danach — weil sie falsch war —, bleiben die schon abgelegten Belege liegen, und dieselbe
/// Sache liegt an zwei Stellen. Genau das war am 18.12.2026 der Fall: Drei Stromvorlagen
/// stellten ihren eigenen Bereich voran, und die Ablage setzte ihn noch einmal davor.</para>
/// <para>Daneben der zweite Fall: ein Beleg, der über einen anderen Weg hereinkam, keinen
/// Bereich bekam und flach unter „Sonstiges“ liegt, obwohl seine Art einen Ordner hat.</para>
/// </remarks>
public sealed class RefileToKindTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 18);
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    // ── Wohin die Vorlage legen würde ──────────────────────────────────────────────────────

    /// <summary>Eine Ebene zu tief wird eine Ebene höher.</summary>
    [Fact]
    public void Ein_zu_tief_abgelegter_Beleg_bekommt_das_richtige_Ziel()
        => Assert.Equal(
            "Wohnen/Strom/Vertrag.pdf",
            DocumentService.KindFolderTarget("stromvertrag", "Wohnen/Wohnen/Strom/Vertrag.pdf"));

    /// <summary>Und einer aus der Schublade zieht in den Ordner seiner Art.</summary>
    [Fact]
    public void Ein_Beleg_unter_Sonstiges_zieht_in_den_Ordner_seiner_Art()
        => Assert.Equal(
            "Wohnen/Strom/Vertrag.pdf",
            DocumentService.KindFolderTarget("stromvertrag", "Sonstiges/Vertrag.pdf"));

    /// <summary>Wer schon richtig liegt, wird nicht angefasst.</summary>
    /// <remarks>
    /// <c>null</c> und nicht der gleiche Pfad: Daran hängt, ob der Schirm den Knopf überhaupt
    /// zeigt. Käme der eigene Pfad zurück, stünde an jedem Beleg ein Angebot, ihn dorthin zu
    /// legen, wo er liegt.
    /// </remarks>
    [Fact]
    public void Ein_richtig_liegender_Beleg_bekommt_kein_Ziel()
        => Assert.Null(DocumentService.KindFolderTarget("stromvertrag", "Wohnen/Strom/Vertrag.pdf"));

    /// <summary>
    /// Eine Vorlage mit Platzhaltern bleibt außen vor.
    /// </summary>
    /// <remarks>
    /// <c>Lebensversicherung/{ziel}/{jahr}</c> bräuchte das Zielobjekt und den Stichtag. Beide
    /// stehen hier nicht zur Verfügung, und einen davon zu raten hieße, einen Ordner zu
    /// erfinden — der Beleg läge danach in „Lebensversicherung/{ziel}/{jahr}“ oder in einem
    /// Ordner namens „Unbekannt“, den niemand gewollt hat. Lieber kein Knopf als einer, der
    /// daneben legt.
    /// </remarks>
    [Fact]
    public void Eine_Vorlage_mit_Platzhaltern_bekommt_kein_Ziel()
        => Assert.Null(DocumentService.KindFolderTarget(
            "statusreport-lv", "Sonstiges/Statusreport.pdf"));

    /// <summary>Ohne Belegart gibt es keine Vorlage.</summary>
    [Fact]
    public void Ohne_Belegart_bekommt_ein_Beleg_kein_Ziel()
        => Assert.Null(DocumentService.KindFolderTarget(null, "Sonstiges/Irgendwas.pdf"));

    /// <summary>
    /// Was nicht in dieser Ablage liegt, wird nicht umgeräumt.
    /// </summary>
    /// <remarks>
    /// Wer von Hand einen Ordner eingerichtet hat, behält ihn. Dieselbe Regel wie bei
    /// <c>RefileAsync</c>: Ein Pfad, dessen erstes Segment kein Bereichsordner ist, stammt
    /// nicht von hier.
    /// </remarks>
    [Fact]
    public void Ein_fremder_Pfad_wird_nicht_umgeraeumt()
        => Assert.Null(DocumentService.KindFolderTarget(
            "stromvertrag", "Meine eigene Ordnung/Strom/Vertrag.pdf"));

    // ── Und das Verschieben selbst ─────────────────────────────────────────────────────────

    /// <summary>
    /// <b>Die Datei wandert, der Eintrag bleibt derselbe.</b>
    /// </summary>
    /// <remarks>
    /// Die Nummer ist das, woran Verknüpfungen, Schlagworte, gelesener Text und Vorgänge
    /// hängen. Ein Umzug, der daran rührte, verlöre beim Aufräumen genau das, wofür man
    /// aufräumt.
    /// </remarks>
    [Fact]
    public async Task Der_Beleg_wandert_und_behaelt_seine_Nummer()
    {
        var id = Beleg("Stromvertrag", "Wohnen/Wohnen/Strom/Vertrag.pdf", "stromvertrag");
        Datei("Wohnen/Wohnen/Strom/Vertrag.pdf");

        var ziel = await Dienst().RefileToKindAsync(id);

        Assert.Equal("Wohnen/Strom/Vertrag.pdf", ziel);
        Assert.True(File.Exists(Absolut("Wohnen/Strom/Vertrag.pdf")));
        Assert.False(File.Exists(Absolut("Wohnen/Wohnen/Strom/Vertrag.pdf")));

        using var pruefung = database.Context();
        var beleg = pruefung.Documents.Single(d => d.Id == id);

        Assert.Equal("Wohnen/Strom/Vertrag.pdf", beleg.RelativePath);
        Assert.Equal("Vertrag.pdf", beleg.FileName);
        Assert.Equal("Stromvertrag", beleg.Title);
        Assert.Equal("stromvertrag", beleg.ScanKind);
    }

    /// <summary>Wer schon richtig liegt, wird nicht bewegt.</summary>
    [Fact]
    public async Task Ein_richtig_liegender_Beleg_wird_nicht_bewegt()
    {
        var id = Beleg("Stromvertrag", "Wohnen/Strom/Vertrag.pdf", "stromvertrag");
        Datei("Wohnen/Strom/Vertrag.pdf");

        Assert.Null(await Dienst().RefileToKindAsync(id));
        Assert.True(File.Exists(Absolut("Wohnen/Strom/Vertrag.pdf")));
    }

    // ── Gerüst ─────────────────────────────────────────────────────────────────────────────

    private DocumentService Dienst()
    {
        var context = database.Context();

        return new DocumentService(
            context,
            TestDatabase.PathService(root),
            new ObjectLabelService(context),
            clock,
            new PdfPigTextReader(),
            NullLogger<DocumentService>.Instance);
    }

    private string Absolut(string relativerPfad)
        => Path.Combine(root, relativerPfad.Replace('/', Path.DirectorySeparatorChar));

    private void Datei(string relativerPfad)
    {
        var ziel = Absolut(relativerPfad);
        Directory.CreateDirectory(Path.GetDirectoryName(ziel)!);
        File.WriteAllText(ziel, "Inhalt");
    }

    private int Beleg(string titel, string relativerPfad, string? art)
    {
        using var context = database.Context();

        var beleg = new Document
        {
            Title = titel,
            FileName = Path.GetFileName(relativerPfad),
            RelativePath = relativerPfad,
            ScanKind = art,
            DocumentDate = new DateOnly(2026, 9, 1),
            ContentHash = Guid.NewGuid().ToString("N"),
        };

        context.Documents.Add(beleg);
        context.SaveChanges();

        return beleg.Id;
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
