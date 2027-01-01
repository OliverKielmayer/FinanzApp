using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Woran ein wartender Beleg schon hängt — und dass der Eingang es sagt.
/// </summary>
/// <remarks>
/// <para>Der Prüfschirm meldete „Ohne Objekt“, auch wenn der Beleg längst verknüpft war. Er las
/// die Wahl <em>auf diesem Schirm</em>, und die ist bei jedem frisch geöffneten Beleg leer. Die
/// Ablage fragte er nicht, weil der Eingang ihm darüber nichts erzählte.</para>
/// <para>Der Fehler ist leise: Nichts geht kaputt, der Dienst löscht keine Verknüpfung, und wer
/// „Ablegen“ drückt, verliert nichts. Teuer wird er beim Lesen — wer der Meldung glaubt, sucht
/// hinterher nach einer Zuordnung, die es gab, oder hängt dasselbe Objekt ein zweites Mal an.</para>
/// <para><b>Warum der Name und nicht die Kennung.</b> Eine Zahl auf dem Schirm beantwortet die
/// Frage nicht, die jemand stellt, wenn er einen Beleg vor sich hat: nicht „welche Kennung“,
/// sondern „welches Ding“.</para>
/// </remarks>
public sealed class EingangVerknuepfungTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 28);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private DocumentService Documents(FinanzAppDbContext context)
        => new(context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    private ScanInboxService Eingang(FinanzAppDbContext context)
        => new(context, Documents(context), clock);

    private int Haus(string name = "Haus Musterweg 3")
    {
        using var context = database.Context();
        // Ohne Marktwert: Geprüft wird der Name, und eine Zahl, die nichts prüft, ist
        // eine Zahl, die irgendwann gegen den echten Bestand verglichen werden muss.
        var haus = new Property { Name = name };
        context.Properties.Add(haus);
        context.SaveChanges();
        return haus.Id;
    }

    private int Fahrzeug(string name = "Musterwagen")
    {
        using var context = database.Context();
        var wagen = new Vehicle { Name = name, Plate = "M-AB 1234" };
        context.Vehicles.Add(wagen);
        context.SaveChanges();
        return wagen.Id;
    }

    /// <summary>Legt einen Beleg ab und meldet ihn im Eingang an.</summary>
    private async Task<(int Eingang, int Dokument)> Einliefern(
        string dateiname = "beleg.pdf", string? absender = null)
    {
        int dokumentId;
        using (var context = database.Context())
        {
            var pfad = Path.Combine(root, "Sonstiges", dateiname);
            Directory.CreateDirectory(Path.GetDirectoryName(pfad)!);
            await File.WriteAllTextAsync(pfad, "Beleg", Encoding.UTF8);

            var dokument = new Document
            {
                Title = Path.GetFileNameWithoutExtension(dateiname),
                RelativePath = $"Sonstiges/{dateiname}",
                FileName = dateiname,
                Extension = ".pdf",
                DocumentDate = new DateOnly(2026, 12, 28),
            };

            context.Documents.Add(dokument);
            context.SaveChanges();
            dokumentId = dokument.Id;
        }

        using var ctx = database.Context();
        var eingang = await Eingang(ctx).AddAsync(dokumentId, absender, targetName: null, pageCount: 1, recognised: false);
        return (eingang, dokumentId);
    }

    private async Task Anhaengen(int dokumentId, LinkTargetType art, int ziel)
    {
        using var context = database.Context();
        await Documents(context).LinkAsync(dokumentId, art, ziel, CancellationToken.None);
    }

    private async Task<ScanInboxItemDto> Zeile(int eingangId)
    {
        using var context = database.Context();
        var liste = await Eingang(context).GetAsync();
        return liste.Items.Single(i => i.Id == eingangId);
    }

    // ── Die Tatsache ───────────────────────────────────────────────────────────────────────

    /// <summary>Hängt der Beleg an einem Objekt, nennt der Eingang es mit Namen.</summary>
    [Fact]
    public async Task Ein_verknuepfter_Beleg_nennt_sein_Objekt()
    {
        var haus = Haus();
        var (eingang, dokument) = await Einliefern();
        await Anhaengen(dokument, LinkTargetType.Property, haus);

        var zeile = await Zeile(eingang);

        var daran = Assert.Single(zeile.LinkedTargets);
        Assert.Equal(LinkTargetType.Property, daran.TargetType);
        Assert.Equal(haus, daran.TargetId);
        Assert.Equal("Haus Musterweg 3", daran.Label);
        Assert.Equal("Immobilie", daran.TargetLabel);
    }

    /// <summary>
    /// Ohne Verknüpfung bleibt die Liste leer — und sie ist nie <c>null</c>.
    /// </summary>
    /// <remarks>
    /// Die Oberfläche zählt darauf (<c>LinkedTargets.Count == 0</c>). Käme hier <c>null</c>,
    /// fiele der ganze Schirm aus, und zwar ausgerechnet im Normalfall.
    /// </remarks>
    [Fact]
    public async Task Ohne_Verknuepfung_bleibt_die_Liste_leer()
    {
        Haus();
        var (eingang, _) = await Einliefern();

        var zeile = await Zeile(eingang);

        Assert.NotNull(zeile.LinkedTargets);
        Assert.Empty(zeile.LinkedTargets);
    }

    /// <summary>
    /// Zwei Objekte am selben Beleg werden beide genannt.
    /// </summary>
    /// <remarks>
    /// Kein gesuchter Sonderfall: Eine Rechnung über Fernsehen und Internet gehört an beide
    /// Verträge, und genau so steht sie im Bestand. Ein einzelnes Feld statt einer Liste hätte
    /// das zweite Objekt stillschweigend verschluckt.
    /// </remarks>
    [Fact]
    public async Task Zwei_Objekte_am_selben_Beleg_werden_beide_genannt()
    {
        var haus = Haus();
        var wagen = Fahrzeug();
        var (eingang, dokument) = await Einliefern();
        await Anhaengen(dokument, LinkTargetType.Property, haus);
        await Anhaengen(dokument, LinkTargetType.Vehicle, wagen);

        var zeile = await Zeile(eingang);

        Assert.Equal(2, zeile.LinkedTargets.Count);
        Assert.Contains(zeile.LinkedTargets, z => z.Label == "Haus Musterweg 3" && z.TargetLabel == "Immobilie");
        Assert.Contains(zeile.LinkedTargets, z => z.Label == "Musterwagen" && z.TargetLabel == "Fahrzeug");
    }

    /// <summary>
    /// Was keinen Namen mehr hat, fällt weg statt namenlos dazustehen.
    /// </summary>
    /// <remarks>
    /// Die Verknüpfung überlebt ihr Objekt: Wird das Haus gelöscht, bleibt die Kante stehen.
    /// Eine Zeile „Hängt an“ ohne Namen dahinter sagt dem Leser nichts, das er nicht schon weiß
    /// — und eine Kennung ist kein Name.
    /// </remarks>
    [Fact]
    public async Task Ein_Objekt_ohne_Namen_faellt_weg()
    {
        var haus = Haus();
        var (eingang, dokument) = await Einliefern();
        await Anhaengen(dokument, LinkTargetType.Property, haus);

        using (var context = database.Context())
        {
            context.Properties.Remove(context.Properties.Single(p => p.Id == haus));
            context.SaveChanges();
        }

        var zeile = await Zeile(eingang);

        Assert.Empty(zeile.LinkedTargets);
    }

    /// <summary>
    /// Die Belege halten ihre Verknüpfungen auseinander.
    /// </summary>
    /// <remarks>
    /// Geholt wird für alle wartenden Belege in einem Zug. Ein Griff, der die Kanten nicht nach
    /// Dokument sortiert, hängte jedem Beleg die Objekte aller anderen an — und auf dem Schirm
    /// sähe das aus wie eine saubere Zuordnung.
    /// </remarks>
    [Fact]
    public async Task Jeder_Beleg_traegt_nur_seine_eigenen_Objekte()
    {
        var haus = Haus();
        var wagen = Fahrzeug();
        var (ersterEingang, erstesDokument) = await Einliefern("erster.pdf");
        var (zweiterEingang, zweitesDokument) = await Einliefern("zweiter.pdf");
        await Anhaengen(erstesDokument, LinkTargetType.Property, haus);
        await Anhaengen(zweitesDokument, LinkTargetType.Vehicle, wagen);

        var erste = await Zeile(ersterEingang);
        var zweite = await Zeile(zweiterEingang);

        Assert.Equal("Haus Musterweg 3", Assert.Single(erste.LinkedTargets).Label);
        Assert.Equal("Musterwagen", Assert.Single(zweite.LinkedTargets).Label);
    }

    // ── Und was daran hängt ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Wo schon etwas hängt, schweigt der Vorschlag aus der gelernten Regel.
    /// </summary>
    /// <remarks>
    /// Das galt vorher und gilt weiter — aber über einen anderen Weg: Beide Auskünfte kommen
    /// jetzt aus derselben Abfrage. Zwei Abfragen derselben Frage liefen auseinander, sobald
    /// eine von beiden nachzieht und die andere nicht, und dann stünde neben einer Tatsache
    /// eine Vermutung, die ihr widerspricht.
    /// </remarks>
    [Fact]
    public async Task Neben_einer_Tatsache_steht_keine_Vermutung()
    {
        var haus = Haus();
        const string absender = "Stadtverwaltung Musterstadt";

        using (var context = database.Context())
        {
            context.FilingRules.Add(new FilingRule
            {
                SenderPattern = absender,
                TargetType = LinkTargetType.Property,
                TargetId = haus,
                LearnedAt = clock.Now,
            });
            context.SaveChanges();
        }

        var (ohne, _) = await Einliefern("ohne.pdf", absender);
        var (mit, dokument) = await Einliefern("mit.pdf", absender);
        await Anhaengen(dokument, LinkTargetType.Property, haus);

        // Ohne Verknüpfung greift die Regel — sonst prüfte der zweite Fall nichts.
        Assert.NotNull((await Zeile(ohne)).SuggestedTarget);

        var verknuepft = await Zeile(mit);
        Assert.Null(verknuepft.SuggestedTarget);
        Assert.Single(verknuepft.LinkedTargets);
    }

    // ── Und was der Schirm daraus macht ────────────────────────────────────────────────────

    private static string Pruefschirm()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Pages", "ScanTriage.razor"));

    /// <summary>
    /// Die Meldung „Ohne Objekt“ fragt beide Quellen.
    /// </summary>
    /// <remarks>
    /// <para>Der Dienst liefert die Auskunft jetzt; sie nützt nichts, wenn der Schirm sie nicht
    /// liest. Genau das war der Fehler: Die Bedingung hing allein an <c>picked</c>, der Wahl auf
    /// diesem Schirm — und die ist bei jedem frisch geöffneten Beleg leer.</para>
    /// <para>Eine Textprüfung und keine gerenderte: Was hier schiefgehen kann, ist das
    /// <em>Vergessen</em> einer der beiden Quellen, und das steht im Quelltext.</para>
    /// </remarks>
    [Fact]
    public void Ohne_Objekt_fragt_die_Wahl_und_die_Ablage()
    {
        var schirm = Pruefschirm();
        var zeile = schirm
            .Split('\n')
            .SingleOrDefault(z => z.Contains("@if (picked is null") && z.Contains("typeId is not null"));

        Assert.NotNull(zeile);
        Assert.Contains("LinkedTargets", zeile);
    }

    /// <summary>
    /// Der Typvorschlag hängt an einer Gültigkeitsfrage und steht nicht bedingungslos da.
    /// </summary>
    /// <remarks>
    /// Ohne sie blieb die fette Vorschlagszeile stehen, nachdem jemand einen anderen Reiter
    /// gewählt hatte — zwei Angaben, die einander auf demselben Schirm widersprechen. Geprüft
    /// wird am Ort: Die Bedingung, die den Vorschlag zeigt, muss die Frage stellen.
    /// </remarks>
    [Fact]
    public void Der_Typvorschlag_verschwindet_wenn_er_verworfen_ist()
    {
        var schirm = Pruefschirm();
        var zeile = schirm
            .Split('\n')
            .SingleOrDefault(z => z.Contains("@if (beleg.SuggestedType is"));

        Assert.NotNull(zeile);
        Assert.Contains("VorschlagGilt", zeile);
        Assert.Contains("typeId == beleg.SuggestedTypeId", schirm);
    }

    public void Dispose()
    {
        database.Dispose();
        if (Directory.Exists(root)) { Directory.Delete(root, recursive: true); }
    }
}
