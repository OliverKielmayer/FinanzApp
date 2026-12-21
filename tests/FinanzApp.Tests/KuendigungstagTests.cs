using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Tag, zu dem gekündigt werden kann, lässt sich eintragen.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Am 21.12.2026 sollten an den Verträgen die
/// Kündigungsfristen nachgetragen werden. Das Feld dafür gab es; wirkungslos blieb es
/// trotzdem. Die Frist ist keine eigene Angabe, sondern wird vom Kündigungstag
/// zurückgerechnet — und <em>der</em> stand in keiner Maske. Er kam allein aus den
/// Startdaten herein. Wer keinen hatte, konnte keinen nachtragen, und wessen eingetragen
/// war, konnte ihn nicht berichtigen.</para>
/// <para><b>Was hier bewacht wird.</b> Beide Richtungen. Dass ein eingetragener Tag in
/// der Datenbank ankommt, <em>und</em> dass er beim nächsten Öffnen wieder im Feld steht.
/// Das sind zwei Wege durch dieselbe Maske — Vorbelegung und Speichern —, und in dieser
/// Anwendung sind solche Paare schon auseinandergelaufen, ohne dass eine Prüfung es sah.
/// Dazu, dass aus Tag und Frist der richtige Stichtag entsteht: Ohne ihn ist das ganze
/// Feld eine Geste.</para>
/// </remarks>
public sealed class KuendigungstagTests : IDisposable
{
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 21);

    /// <summary>
    /// Eingetragen, gespeichert — und beim Wiederöffnen steht er da.
    /// </summary>
    [Fact]
    public async Task Der_Kuendigungstag_laesst_sich_eintragen_und_kommt_wieder()
    {
        var angelegt = await Masken().CreateAsync(CreateObjectType.Contract, Felder());

        var ergebnis = await Masken().UpdateAsync(
            CreateObjectType.Contract, angelegt.Id!.Value,
            new Dictionary<string, string?>(
                (await Masken().GetFormAsync(CreateObjectType.Contract, angelegt.Id.Value))!.Values)
            {
                ["noticeTo"] = "2027-06-15",
                ["notice"] = "6",
            });

        Assert.True(ergebnis.Ok);

        using (var context = database.Context())
        {
            var vertrag = context.Contracts.Single(c => c.Id == angelegt.Id.Value);
            Assert.Equal(new DateOnly(2027, 6, 15), vertrag.NoticeToDate);
            Assert.Equal(6, vertrag.NoticePeriodWeeks);
        }

        // Der zweite Weg: Was gespeichert ist, muss die Maske auch wieder hergeben.
        var erneut = await Masken().GetFormAsync(CreateObjectType.Contract, angelegt.Id.Value);

        Assert.Equal("2027-06-15", erneut!.Values.GetValueOrDefault("noticeTo"));
        Assert.Equal("6", erneut.Values.GetValueOrDefault("notice"));
    }

    /// <summary>
    /// Aus Tag und Frist entsteht der Stichtag — sechs Wochen davor.
    /// </summary>
    /// <remarks>
    /// Das ist der Zweck der beiden Felder. Ohne diese Prüfung könnte der Tag gespeichert
    /// werden und trotzdem nichts bewirken.
    /// </remarks>
    [Fact]
    public async Task Aus_Tag_und_Frist_entsteht_der_Stichtag()
    {
        var angelegt = await Masken().CreateAsync(
            CreateObjectType.Contract,
            new Dictionary<string, string?>(Felder())
            {
                ["noticeTo"] = "2027-06-15",
                ["notice"] = "6",
            });

        using var context = database.Context();
        var vertrag = context.Contracts.Single(c => c.Id == angelegt.Id!.Value);

        // 15.06.2027 minus sechs Wochen
        Assert.Equal(new DateOnly(2027, 5, 4), vertrag.NoticeDeadline);
    }

    /// <summary>
    /// Ohne Tag gibt es keinen Stichtag — auch mit Frist nicht.
    /// </summary>
    /// <remarks>
    /// Genau die Lage, in der alle Verträge des Bestands am 21.12.2026 standen: Wochen
    /// eintragbar, Tag nicht. Die Prüfung hält fest, dass die Frist allein nichts ergibt
    /// — damit niemand sie später „repariert“, indem er von heute aus rechnet.
    /// </remarks>
    [Fact]
    public async Task Eine_Frist_ohne_Tag_ergibt_keinen_Stichtag()
    {
        var angelegt = await Masken().CreateAsync(
            CreateObjectType.Contract,
            new Dictionary<string, string?>(Felder()) { ["notice"] = "6" });

        using var context = database.Context();

        Assert.Null(context.Contracts.Single(c => c.Id == angelegt.Id!.Value).NoticeDeadline);
    }

    /// <summary>
    /// Die Maske bietet das Feld überhaupt an.
    /// </summary>
    /// <remarks>
    /// Die Prüfungen darüber schicken Werte an den Dienst. Dass jemand das Feld auf dem
    /// Schirm <em>findet</em>, zeigen sie nicht — und genau daran lag es.
    /// </remarks>
    [Fact]
    public async Task Die_Maske_bietet_den_Kuendigungstag_an()
    {
        var maske = await Masken().GetFormAsync(CreateObjectType.Contract, null);

        var feld = Assert.Single(maske!.Fields, f => f.Key == "noticeTo");

        Assert.Contains("ündig", feld.Label, StringComparison.Ordinal);
        Assert.Contains(maske.Fields, f => f.Key == "notice");
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private DocumentService Dokumente(FinanzAppDbContext context) => new(
        context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
        new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    private CreateFormService Masken()
    {
        var context = database.Context();
        return new CreateFormService(
            context, clock, Dokumente(context), new ObjectLabelService(context),
            new NoPolicyDocumentAnalyzer());
    }

    private static Dictionary<string, string?> Felder() => new()
    {
        ["provider"] = "Stadtwerke Musterstadt",
        ["name"] = "Strom",
        ["amount"] = "100,00",
        ["rhythm"] = nameof(PremiumInterval.Monthly),
        ["objekt"] = "Lebenshaltung",
    };

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
