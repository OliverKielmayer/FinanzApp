using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Kündigungsfrist eines Vertrags zählt in Monaten.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Sie stand bis zum 21.12.2026 in Wochen. Beim Versuch,
/// die Frist eines Stromvertrags nachzutragen, stellte sich heraus, dass die Einheit nicht
/// zu den Belegen passt: Der Vertrag nennt „1 Monat“, und kein Versorger rechnet in Wochen.
/// Vier Wochen sind aber nicht ein Monat. Je nach Zielmonat liegen bis zu drei Tage
/// dazwischen — und zwar in die gefährliche Richtung: Vier Wochen vor einem Termin ist
/// <em>später</em> als einen Monat vorher. Wer sich auf die umgerechnete Zahl verlassen
/// hätte, wäre an einem Tag erinnert worden, an dem die Frist schon abgelaufen war.</para>
/// <para><b>Was hier bewacht wird.</b> Dass gerechnet wird wie im Kalender und nicht in
/// Tagen: ein Monat vor dem 31.03. ist der 28.02., nicht der 03.03. Dass die Anzeige die
/// Einzahl kennt — „1 Monat“ ist in dieser Anwendung der häufigste Wert überhaupt, anders
/// als eine Eins bei Wochen es je war. Und dass kein Bildschirm die alte Einheit behalten
/// hat: Beim Umbau waren es neun Stellen in sieben Dateien, verteilt über Modell, Dienste,
/// Bericht und Oberfläche. Eine übersehene hätte Wochen angezeigt und Monate gerechnet.</para>
/// </remarks>
public sealed class KuendigungsfristTests : IDisposable
{
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 21);

    /// <summary>
    /// Der Grund für den ganzen Umbau: Ein Monat ist nicht vier Wochen.
    /// </summary>
    [Fact]
    public void Ein_Monat_ist_nicht_vier_Wochen()
    {
        var stichtag = Vertrag(new DateOnly(2027, 8, 15), monate: 1).NoticeDeadline;

        Assert.Equal(new DateOnly(2027, 7, 15), stichtag);

        // Vier Wochen hätten den 18.07. ergeben: drei Tage nach dem Tag, an dem die Frist
        // wirklich abläuft. Nicht ungenau, sondern zu spät.
        Assert.NotEqual(new DateOnly(2027, 7, 18), stichtag);
    }

    /// <summary>
    /// Vor einem Monatsende klemmt die Frist auf den letzten Tag des kürzeren Monats.
    /// </summary>
    /// <remarks>
    /// Den 31. Februar gibt es nicht. In Tagen gerechnet wäre der Stichtag der 03.03. —
    /// also nach dem 28.02., zu dem noch gekündigt werden kann. So rechnet auch § 188
    /// Abs. 3 BGB.
    /// </remarks>
    [Fact]
    public void Vor_einem_Monatsende_klemmt_die_Frist_auf_den_kuerzeren_Monat()
    {
        Assert.Equal(
            new DateOnly(2027, 2, 28),
            Vertrag(new DateOnly(2027, 3, 31), monate: 1).NoticeDeadline);
    }

    /// <summary>Mehrere Monate zählen als Monate, nicht als Vielfache von vier Wochen.</summary>
    [Fact]
    public void Drei_Monate_zaehlen_drei_Monate_zurueck()
    {
        Assert.Equal(
            new DateOnly(2027, 3, 15),
            Vertrag(new DateOnly(2027, 6, 15), monate: 3).NoticeDeadline);
    }

    /// <summary>Ohne Frist ist der Stichtag der Kündigungstag selbst.</summary>
    [Fact]
    public void Ohne_Frist_ist_der_Stichtag_der_Kuendigungstag()
    {
        Assert.Equal(
            new DateOnly(2027, 6, 15),
            Vertrag(new DateOnly(2027, 6, 15), monate: 0).NoticeDeadline);
    }

    /// <summary>Ohne Kündigungstag gibt es nichts, wovon zurückzurechnen wäre.</summary>
    [Fact]
    public void Ohne_Kuendigungstag_gibt_es_keinen_Stichtag()
    {
        Assert.Null(Vertrag(null, monate: 3).NoticeDeadline);
    }

    /// <summary>
    /// Ein Monat steht in der Einzahl da.
    /// </summary>
    /// <remarks>
    /// In Wochen stand hier fast nie eine Eins. In Monaten ist sie der häufigste Wert
    /// überhaupt — Strom, Wasser und Mobilfunk kündigen alle einen Monat vorher. „1 Monate“
    /// stünde also auf den meisten Verträgen.
    /// </remarks>
    [Fact]
    public void Eine_Frist_von_einem_Monat_steht_in_der_Einzahl()
    {
        var zeile = HoldingMeta.ForContract(Vertrag(new DateOnly(2027, 6, 15), monate: 1));

        Assert.Contains("Kündigungsfrist 1 Monat", zeile, StringComparison.Ordinal);
        Assert.DoesNotContain("1 Monate", zeile, StringComparison.Ordinal);
    }

    /// <summary>Mehrere stehen in der Mehrzahl.</summary>
    [Fact]
    public void Eine_Frist_von_mehreren_Monaten_steht_in_der_Mehrzahl()
    {
        Assert.Contains(
            "Kündigungsfrist 3 Monate",
            HoldingMeta.ForContract(Vertrag(new DateOnly(2027, 6, 15), monate: 3)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Maske fragt nach Monaten.
    /// </summary>
    /// <remarks>
    /// Die Beschriftung ist der einzige Ort, an dem jemand die Einheit erfährt. Stünde dort
    /// „Wochen“ und rechnete die Anwendung Monate, wäre jeder eingetragene Wert falsch — und
    /// nichts daran sichtbar.
    /// </remarks>
    [Fact]
    public async Task Die_Maske_fragt_nach_Monaten()
    {
        var maske = await Masken().GetFormAsync(CreateObjectType.Contract, null, null, null);
        var feld = Assert.Single(maske!.Fields, f => f.Key == "notice");

        Assert.Contains("Monaten", feld.Label, StringComparison.Ordinal);
        Assert.DoesNotContain("Wochen", feld.Label, StringComparison.Ordinal);
    }

    /// <summary>
    /// Kein Bildschirm rechnet die Frist mehr in Wochen.
    /// </summary>
    /// <remarks>
    /// Der Umbau ging durch sieben Dateien. Diese Prüfung sieht in die Bildschirme, die ins
    /// Testverzeichnis kopiert werden — dort steht die Anzeige, und dort fiele eine
    /// übersehene Stelle niemandem auf, weil sie sich richtig anfühlt und falsch rechnet.
    /// </remarks>
    [Fact]
    public void Kein_Bildschirm_rechnet_die_Frist_in_Wochen()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");
        Assert.True(Directory.Exists(wurzel), $"Bildschirme fehlen: {wurzel}");

        var treffer = new List<string>();

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories))
        {
            foreach (var zeile in OhneKommentare(File.ReadAllText(datei)).Split('\n'))
            {
                if (zeile.Contains("NoticePeriod", StringComparison.Ordinal)
                    && zeile.Contains("Woche", StringComparison.Ordinal))
                {
                    treffer.Add($"{Path.GetFileName(datei)}: {zeile.Trim()}");
                }
            }
        }

        Assert.True(treffer.Count == 0, string.Join("\n", treffer));
    }

    /// <summary>Der Messgriff findet eine Zeile, die beides trägt.</summary>
    /// <remarks>
    /// Ohne diese Selbstprobe wäre die Prüfung darüber auch dann grün, wenn sie am falschen
    /// Ort suchte oder das Verzeichnis leer wäre.
    /// </remarks>
    [Fact]
    public void Der_Messgriff_erkennt_eine_Zeile_mit_Wochen()
    {
        const string zeile = "    @contract.NoticePeriodMonths Wochen zum @Datum";

        Assert.Contains("NoticePeriod", zeile, StringComparison.Ordinal);
        Assert.Contains("Woche", zeile, StringComparison.Ordinal);
        Assert.Empty(OhneKommentare("@* " + zeile + " *@").Trim());
    }

    private static string OhneKommentare(string text)
    {
        var ohne = System.Text.RegularExpressions.Regex.Replace(
            text, @"@\*.*?\*@", string.Empty,
            System.Text.RegularExpressions.RegexOptions.Singleline);

        return string.Join('\n', ohne.Split('\n')
            .Where(z => !z.TrimStart().StartsWith("//", StringComparison.Ordinal)
                        && !z.TrimStart().StartsWith("///", StringComparison.Ordinal)));
    }

    private static Contract Vertrag(DateOnly? kuendbarZum, int monate) => new()
    {
        Name = "Strom",
        Provider = "Stadtwerke Musterstadt",
        NoticeToDate = kuendbarZum,
        NoticePeriodMonths = monate,
    };

    private CreateFormService Masken()
    {
        var context = database.Context();
        return new CreateFormService(
            context, clock,
            new DocumentService(
                context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
                new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
            new ObjectLabelService(context), new NoPolicyDocumentAnalyzer());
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
