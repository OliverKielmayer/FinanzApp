using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Einem selbst angelegten Vorgang einen Beleg aus der Ablage zuordnen.
/// </summary>
/// <remarks>
/// <para>Der Fall, aus dem es entstand: Eine von Hand eingetragene Mail nennt „1 Anhang“, der
/// Anhang liegt längst in der Ablage — und die Zeile führt nirgendwohin, weil nichts die
/// beiden verbindet. Beim Anlegen ließ sich ein Ziel mitgeben, danach nie mehr.</para>
/// <para>Die Anwendung behauptete dabei, es liege kein Beleg in der Ablage. Nachgesehen hatte
/// das niemand.</para>
/// </remarks>
public sealed class TaskBelegTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 11, 21);

    private TaskService Dienst(FinanzAppDbContext context)
        => new(context, clock, new ObjectLabelService(context));

    private int Beleg(string titel)
    {
        using var context = database.Context();

        var dokument = new Document
        {
            Title = titel,
            FileName = titel + ".pdf",
            RelativePath = titel + ".pdf",
            ContentHash = Guid.NewGuid().ToString("N"),
        };

        context.Documents.Add(dokument);
        context.SaveChanges();

        return dokument.Id;
    }

    private async Task<TaskItemDto> EigenerVorgangAsync()
    {
        using var context = database.Context();

        return await Dienst(context).CreateAsync(new CreateTaskRequest
        {
            Title = "Beitragsrechnung ansehen",
            Detail = "Mail mit einem Anhang",
        });
    }

    private async Task<TaskItemDto> AbgeleiteterVorgangAsync()
    {
        using (var context = database.Context())
        {
            context.Policies.Add(new Policy
            {
                Name = "Hausrat",
                Provider = "Musterversicherung",
                PolicyNumber = "MV-4711",
                Premium = 42m,
                PremiumInterval = PremiumInterval.Monthly,
                IsCapitalForming = false,
                NoticePeriodMonths = 3,
                EndsOn = new DateOnly(2027, 4, 30),
            });

            context.SaveChanges();
        }

        using var lesen = database.Context();
        var liste = await Dienst(lesen).GetListAsync(TaskState.Open);

        return liste.Items.Single(i => i.Source == TaskSource.ContractNotice);
    }

    private async Task<bool> ZuordnenAsync(int id, int? beleg)
    {
        using var context = database.Context();

        return await Dienst(context).LinkDocumentAsync(id, beleg);
    }

    private async Task<TaskItemDto> LesenAsync(int id)
    {
        using var context = database.Context();
        var liste = await Dienst(context).GetListAsync(TaskState.Open);

        return liste.Items.Single(i => i.Id == id);
    }

    // ── Zuordnen ─────────────────────────────────────────────────────────────────────────

    /// <summary>Ein Beleg lässt sich zuordnen, und die Zeile zeigt danach auf ihn.</summary>
    /// <remarks>
    /// Auf den Beleg und nicht in eine Verknüpfungstabelle: Genau dieses Feld liest die Liste,
    /// wenn sie entscheidet, wohin ein Antippen führt.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_laesst_sich_zuordnen()
    {
        var vorgang = await EigenerVorgangAsync();
        var beleg = Beleg("Beitragsrechnung");

        Assert.True(await ZuordnenAsync(vorgang.Id, beleg));

        var nachher = await LesenAsync(vorgang.Id);

        Assert.Equal(LinkTargetType.Document, nachher.SourceType);
        Assert.Equal(beleg, nachher.SourceId);
    }

    /// <summary>Die Zuordnung lässt sich wieder lösen.</summary>
    /// <remarks>
    /// Wer falsch gegriffen hat, soll es zurücknehmen können. Eine Verknüpfung, die nur
    /// entsteht und nie vergeht, lädt dazu ein, lieber gar nicht zu greifen.
    /// </remarks>
    [Fact]
    public async Task Die_Zuordnung_laesst_sich_wieder_loesen()
    {
        var vorgang = await EigenerVorgangAsync();
        await ZuordnenAsync(vorgang.Id, Beleg("Beitragsrechnung"));

        Assert.True(await ZuordnenAsync(vorgang.Id, null));

        var nachher = await LesenAsync(vorgang.Id);

        Assert.Null(nachher.SourceId);
    }

    /// <summary>Ein Beleg, den es nicht gibt, wird abgewiesen.</summary>
    [Fact]
    public async Task Ein_Beleg_der_nicht_da_ist_wird_abgewiesen()
    {
        var vorgang = await EigenerVorgangAsync();

        var fehler = await Assert.ThrowsAsync<ArgumentException>(
            () => ZuordnenAsync(vorgang.Id, 9999));

        Assert.Contains("Beleg", fehler.Message);
    }

    /// <summary>Einen Vorgang, den es nicht gibt, meldet der Dienst als nicht gefunden.</summary>
    [Fact]
    public async Task Einen_Vorgang_den_es_nicht_gibt_meldet_er()
    {
        Assert.False(await ZuordnenAsync(9999, Beleg("Beitragsrechnung")));
    }

    // ── Was die Anwendung selbst ableitet ────────────────────────────────────────────────

    /// <summary>Ein abgeleiteter Vorgang nimmt keine Zuordnung an.</summary>
    /// <remarks>
    /// Sein Ziel wird bei jeder Neuberechnung frisch gesetzt. Eine hier eingetragene Zuordnung
    /// wäre beim nächsten Blick auf die Liste spurlos weg — abgewiesen ist besser als lautlos
    /// verloren, weil nur das Abweisen jemand bemerkt.
    /// </remarks>
    [Fact]
    public async Task Ein_abgeleiteter_Vorgang_nimmt_keine_Zuordnung()
    {
        var vorgang = await AbgeleiteterVorgangAsync();
        var beleg = Beleg("Beitragsrechnung");

        var fehler = await Assert.ThrowsAsync<ArgumentException>(
            () => ZuordnenAsync(vorgang.Id, beleg));

        Assert.Contains("Neuberechnung", fehler.Message);
    }

    public void Dispose() => database.Dispose();
}
