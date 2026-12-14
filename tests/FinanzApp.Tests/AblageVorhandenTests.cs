using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Ob ein Beleg seine Datei noch hat — in einem Zug statt einzeln.
/// </summary>
/// <remarks>
/// <para>Die Belegliste fragte das je Beleg bei der Platte nach. Im Container über die
/// eingebundene Platte kostet eine solche Frage rund drei Millisekunden; mal der Zahl der
/// Belege lagen damit Sekunden vor jeder Liste — und vor jedem Tastendruck in der Suche noch
/// einmal. Jetzt wird das Verzeichnis einmal gelesen.</para>
/// <para><b>Was hier nicht geprüft wird und warum:</b> dass der kürzere Weg nicht aus dem
/// Wurzelordner herausführt. Eine solche Prüfung könnte gar nicht scheitern — die
/// Momentaufnahme entsteht aus dem Wurzelordner, also steht nichts darin, was außerhalb liegt.
/// Der Zaun hält hier durch den Bau und nicht durch eine Abfrage. Eine Prüfung, die nicht
/// scheitern kann, behauptete eine Wachsamkeit, die es nicht gibt.</para>
/// </remarks>
public sealed class AblageVorhandenTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 14);
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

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

    /// <summary>Legt eine Datei wirklich an — hier geht es gerade darum, dass sie liegt.</summary>
    private void Datei(string relativerPfad)
    {
        var ziel = Path.Combine(root, relativerPfad.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(ziel)!);
        File.WriteAllText(ziel, "Inhalt");
    }

    private void Beleg(string titel, string relativerPfad)
    {
        using var context = database.Context();

        context.Documents.Add(new Document
        {
            Title = titel,
            FileName = Path.GetFileName(relativerPfad),
            RelativePath = relativerPfad,
            DocumentDate = new DateOnly(2026, 6, 1),
            ContentHash = Guid.NewGuid().ToString("N"),
        });

        context.SaveChanges();
    }

    private async Task<bool> LiegtAsync(string titel)
        => (await Dienst().SearchAsync(titel)).Documents.Single().FileExists;

    [Fact]
    public async Task Eine_vorhandene_Datei_gilt_als_vorhanden()
    {
        Datei("Obenauf.pdf");
        Beleg("Obenauf", "Obenauf.pdf");

        Assert.True(await LiegtAsync("Obenauf"));
    }

    /// <summary>
    /// Auch tief im Baum.
    /// </summary>
    /// <remarks>
    /// Die schärfste der vier. Belege liegen nach Bereichen in Unterordnern; ein
    /// Verzeichnislesen, das nur die oberste Ebene nimmt, meldete praktisch jeden Beleg der
    /// Ablage als verschwunden — und zwar schnell und selbstbewusst.
    /// </remarks>
    [Fact]
    public async Task Eine_Datei_im_Unterordner_gilt_auch_als_vorhanden()
    {
        Datei("Versicherung/Hausrat/Tiefdrin.pdf");
        Beleg("Tiefdrin", "Versicherung/Hausrat/Tiefdrin.pdf");

        Assert.True(await LiegtAsync("Tiefdrin"));
    }

    [Fact]
    public async Task Eine_fehlende_Datei_meldet_sich_als_fehlend()
    {
        Beleg("Verschollen", "Versicherung/Verschollen.pdf");

        Assert.False(await LiegtAsync("Verschollen"));
    }

    /// <summary>Beide Wege zur selben Auskunft dürfen nicht auseinanderlaufen.</summary>
    [Fact]
    public void Die_Momentaufnahme_sagt_dasselbe_wie_der_Einzelzugriff()
    {
        Datei("Da.pdf");
        Datei("Tief/Auch_da.pdf");

        var pfade = TestDatabase.PathService(root);
        var momentaufnahme = pfade.Vorhandene();

        foreach (var pfad in new[] { "Da.pdf", "Tief/Auch_da.pdf", "Weg.pdf", "Tief/Weg.pdf" })
        {
            Assert.Equal(pfade.Exists(pfad), pfade.Exists(pfad, momentaufnahme));
        }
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
