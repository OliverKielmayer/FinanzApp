using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Vertragsnummer im Vertrag und die aus dem Beleg gelesene.
/// </summary>
/// <remarks>
/// <para>Die Belegübernahme schreibt die gelesene Nummer in die Kennzahlen und nie in den
/// Vertrag — dort gilt „was leer ist, wird ergänzt, und nur das“. Nach einem Umzug steht
/// damit im Kopf der Seite die alte Nummer und darunter die neue, beide als Tatsache, und
/// nichts dazwischen sagt, dass sich zwei widersprechen.</para>
/// <para>Es hängt mehr daran als die Anzeige: Ein Beleg findet seinen Vertrag zuerst über die
/// Ziffern dieser Nummer. Stimmt sie nicht, rettet sich die Zuordnung über den Anbieternamen
/// im Text — bis es zwei Verträge desselben Anbieters gibt.</para>
/// </remarks>
public sealed class VertragsnummerTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 6, 15);
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly int vertrag;

    /// <summary>Der Schlüssel kommt von der Belegart, damit er nicht zweimal gepflegt wird.</summary>
    private static string Schluessel => DocumentKindLibrary.PowerContract.TargetNumberField;

    public VertragsnummerTests()
    {
        using var context = database.Context();

        var contract = new Contract
        {
            Name = "Strom Musterstadt",
            Provider = "Stadtwerke Musterstadt",
            ContractNumber = "111 222 333",
            Amount = 70m,
            PaymentInterval = PremiumInterval.Monthly,
        };

        context.Contracts.Add(contract);
        context.SaveChanges();

        vertrag = contract.Id;
    }

    private PropertyService Dienst()
    {
        var context = database.Context();

        return new PropertyService(
            context,
            new DocumentService(
                context,
                TestDatabase.PathService(root),
                new ObjectLabelService(context),
                clock,
                new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
            clock,
            new ParticipationService(context, TestDatabase.SignedIn(null)));
    }

    private Task<ContractDetailDto> GelesenAsync(string nummer, DateOnly? ab = null)
        => Dienst().AddContractFactAsync(vertrag, new AddContractFactRequest
        {
            Key = Schluessel,
            Label = "Vertragskonto",
            Kind = ContractFactKind.Text,
            Text = nummer,
            ValidFrom = ab ?? new DateOnly(2026, 1, 1),
        });

    // ── Wann es ein Widerspruch ist ──────────────────────────────────────────────────────

    /// <summary>Zwei Schreibweisen derselben Nummer sind kein Widerspruch.</summary>
    /// <remarks>
    /// Der Beleg schreibt sie in Dreiergruppen, die Bank ohne Lücken. Ohne den Griff auf die
    /// Ziffern meldete die Seite einen Widerspruch zwischen einer Nummer und sich selbst —
    /// und böte an, sie durch sich selbst zu ersetzen.
    /// </remarks>
    [Fact]
    public async Task Zwei_Schreibweisen_derselben_Nummer_sind_kein_Widerspruch()
    {
        var nachher = await GelesenAsync("111222333");

        Assert.Null(nachher.ConflictingNumber);
    }

    /// <summary>Eine andere Nummer meldet sich.</summary>
    [Fact]
    public async Task Eine_andere_Nummer_meldet_sich()
    {
        var nachher = await GelesenAsync("444 555 666");

        Assert.Equal("444 555 666", nachher.ConflictingNumber);
    }

    /// <summary>Ohne gelesene Nummer gibt es nichts zu melden.</summary>
    /// <remarks>
    /// Der häufigste Fall. Ein Block, der dann trotzdem dasteht, lehrt die Leserin, ihn zu
    /// übersehen — und dann übersieht sie ihn auch, wenn er etwas zu sagen hat.
    /// </remarks>
    [Fact]
    public async Task Ohne_gelesene_Nummer_meldet_sich_nichts()
    {
        var vorher = await Dienst().GetContractAsync(vertrag);

        Assert.NotNull(vorher);
        Assert.Null(vorher.ConflictingNumber);
    }

    /// <summary>Eine erst künftig geltende Zeile zählt nicht.</summary>
    /// <remarks>
    /// Ein zum Jahreswechsel vereinbarter Tarif bringt eine neue Nummer mit, die heute noch
    /// nicht gilt. Sie als Widerspruch zu melden hiesse, zum Übernehmen von etwas zu raten,
    /// das noch nicht in Kraft ist.
    /// </remarks>
    [Fact]
    public async Task Eine_erst_kuenftig_geltende_Zeile_zaehlt_nicht()
    {
        var nachher = await GelesenAsync("444 555 666", new DateOnly(2027, 1, 1));

        Assert.Null(nachher.ConflictingNumber);
    }

    // ── Das Übernehmen ───────────────────────────────────────────────────────────────────

    /// <summary>Übernehmen schreibt die gelesene Nummer in den Vertrag.</summary>
    [Fact]
    public async Task Uebernehmen_schreibt_sie_in_den_Vertrag()
    {
        await GelesenAsync("444 555 666");

        var nachher = await Dienst().AdoptContractNumberAsync(vertrag);

        Assert.Equal("444 555 666", nachher.ContractNumber);
        Assert.Null(nachher.ConflictingNumber);
    }

    /// <summary>Ohne gelesene Nummer gibt es nichts zu übernehmen.</summary>
    [Fact]
    public async Task Ohne_gelesene_Nummer_gibt_es_nichts_zu_uebernehmen()
    {
        var fehler = await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst().AdoptContractNumberAsync(vertrag));

        Assert.Contains("gelesen", fehler.Message);
    }

    /// <summary>Dieselbe Nummer lässt sich nicht übernehmen.</summary>
    /// <remarks>
    /// Sonst meldete die Seite Erfolg für einen Klick, der nichts getan hat — und die nächste
    /// Leserin glaubte, der Widerspruch sei aufgelöst worden.
    /// </remarks>
    [Fact]
    public async Task Dieselbe_Nummer_laesst_sich_nicht_uebernehmen()
    {
        await GelesenAsync("111222333");

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst().AdoptContractNumberAsync(vertrag));

        Assert.Contains("schon", fehler.Message);
    }

    /// <summary>Die künftige Zeile lässt sich heute nicht übernehmen.</summary>
    [Fact]
    public async Task Eine_erst_kuenftige_Nummer_laesst_sich_nicht_uebernehmen()
    {
        await GelesenAsync("444 555 666", new DateOnly(2027, 1, 1));

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst().AdoptContractNumberAsync(vertrag));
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
