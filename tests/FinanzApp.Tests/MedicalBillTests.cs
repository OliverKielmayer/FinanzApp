using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Regel, die im ganzen PKV-Bereich durchschlägt: der Eigenanteil ist eine gebuchte Ausgabe,
/// keine offene Forderung. Sie steht deshalb hier als Test und nicht nur als Kommentar.
/// </summary>
public sealed class MedicalBillTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 8, 23);
    private readonly string root = Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Eigenanteil_zaehlt_nicht_als_offene_Forderung()
    {
        var bill = await CreateBillAsync(gross: 690m, ownShare: 164.20m);

        Assert.Equal(525.80m, bill.ExpectedReimbursement);
        Assert.Equal(525.80m, bill.OpenAmount);

        // Der Eigenanteil taucht im offenen Betrag nirgends auf.
        Assert.NotEqual(bill.GrossAmount, bill.OpenAmount);
        Assert.Equal(bill.GrossAmount - bill.OwnShare, bill.OpenAmount);
    }

    [Fact]
    public async Task Abgeschlossener_Vorgang_hat_nichts_mehr_offen()
    {
        var service = CreateService();
        var bill = await CreateBillAsync(gross: 500m, ownShare: 100m);

        var completed = await service.AdvanceAsync(bill.Id, MedicalBillStatus.Completed);

        Assert.NotNull(completed);
        Assert.Equal(0m, completed.OpenAmount);
    }

    [Fact]
    public async Task Abgelehnter_Vorgang_fordert_nichts_mehr()
    {
        var service = CreateService();
        var bill = await CreateBillAsync(gross: 300m, ownShare: 0m);

        var rejected = await service.AdvanceAsync(bill.Id, MedicalBillStatus.Rejected);

        Assert.NotNull(rejected);
        Assert.Equal(0m, rejected.OpenAmount);
    }

    [Fact]
    public async Task Eigenanteil_groesser_als_Rechnung_wird_abgewiesen()
    {
        var service = CreateService();

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(new CreateMedicalBillRequest
        {
            Provider = "Dr. Test",
            BillDate = new DateOnly(2026, 8, 1),
            GrossAmount = 100m,
            OwnShare = 150m,
        }));
    }

    [Fact]
    public async Task Zahlung_unter_der_Erwartung_gilt_als_teilweise_erstattet()
    {
        var service = CreateService();
        // Erwartet werden 700 (800 minus 100 Eigenanteil), eingegangen sind nur 600.
        var bill = await CreateBillAsync(gross: 800m, ownShare: 100m);
        Assert.Equal(700m, bill.ExpectedReimbursement);

        var transactionId = AddIncome(600m, new DateOnly(2026, 8, 20), "Erstattung");

        var linked = await service.LinkPaymentAsync(bill.Id, new LinkPaymentRequest
        {
            TransactionId = transactionId,
        });

        Assert.NotNull(linked);
        Assert.Equal(MedicalBillStatus.PartiallyReimbursed, linked.Status);
        Assert.Equal(600m, linked.ActualReimbursement);
    }

    [Fact]
    public async Task Passende_Buchung_steht_als_bester_Treffer_oben()
    {
        var service = CreateService();
        var bill = await CreateBillAsync(gross: 780m, ownShare: 100m, billNumber: "R-2026-098",
            submittedAt: new DateTime(2026, 7, 25, 9, 0, 0, DateTimeKind.Local));

        AddIncome(612.40m, new DateOnly(2026, 8, 19), "Irgendein Eingang");
        var expected = AddIncome(680m, new DateOnly(2026, 8, 21), "Erstattung PKV R-2026-098");

        var candidates = await service.GetPaymentCandidatesAsync(bill.Id);

        Assert.NotEmpty(candidates);
        Assert.Equal(expected, candidates[0].TransactionId);
        Assert.True(candidates[0].IsBestMatch);
        Assert.True(candidates[0].Score > candidates.Skip(1).Select(c => c.Score).DefaultIfEmpty(0).Max());
    }

    /// <summary>
    /// Auch wenn das Fenster voll ist, kommt die Erstattung zum Vorschein.
    /// </summary>
    /// <remarks>
    /// <para>Das Suchfenster läuft von der Einreichung vier Monate vorwärts; die Erstattung
    /// trifft in den Wochen danach ein, also an seinem Anfang. Die Vorauswahl nahm daraus aber
    /// die jüngsten fünfzig Eingänge und schnitt damit genau diesen Anfang ab.</para>
    /// <para>Die Bewertung sagt das Gegenteil: Der erste Monat nach der Einreichung bringt die
    /// volle Punktzahl für das Datum. Hier wird die Erstattung früh gutgeschrieben und das
    /// Fenster danach gefüllt — nach Buchungstag steht sie damit ganz hinten.</para>
    /// <para>Die Beträge und Empfänger sind erfunden.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Erstattung_wird_nicht_von_juengeren_Eingaengen_verdraengt()
    {
        var service = CreateService();
        var bill = await CreateBillAsync(gross: 780m, ownShare: 100m, billNumber: "R-2026-311",
            submittedAt: new DateTime(2026, 7, 25, 9, 0, 0, DateTimeKind.Local));

        var erwartet = AddIncome(680m, new DateOnly(2026, 7, 28), "Erstattung PKV R-2026-311");

        // Das Fenster von vorne auffüllen, alles jünger als die Erstattung.
        string[] empfaenger = ["Musterkasse", "Mustergenossenschaft", "Musterbund", "Musterwerk"];
        var i = 0;
        for (var tag = new DateOnly(2026, 8, 1); tag <= new DateOnly(2026, 8, 18); tag = tag.AddDays(1))
        {
            for (var n = 0; n < 3; n++, i++)
            {
                AddIncome(25m + (i % 40), tag, empfaenger[i % empfaenger.Length]);
            }
        }

        using (var context = database.Context())
        {
            Assert.True(context.Transactions.Count(t => t.Kind == TransactionKind.Income) > 50);
        }

        var candidates = await service.GetPaymentCandidatesAsync(bill.Id);

        var treffer = Assert.Single(candidates, c => c.TransactionId == erwartet);
        Assert.True(treffer.IsBestMatch);
        Assert.Equal(680m, treffer.Amount);
    }

    // ── Löschen ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Eine erfasste Rechnung lässt sich löschen.
    /// </summary>
    /// <remarks>
    /// Der Fall dahinter: ein falsch gescanntes Blatt, aus dem beim Einlesen eine Arztrechnung
    /// wurde. Der Beleg lässt sich wegwerfen, die Rechnung blieb — und „abgelehnt“ zu sagen
    /// wäre gelogen, denn es gab nie eine Forderung.
    /// </remarks>
    [Fact]
    public async Task Eine_erfasste_Rechnung_laesst_sich_loeschen()
    {
        var bill = await CreateBillAsync(gross: 300m, ownShare: 0m);

        Assert.True(await CreateService().DeleteAsync(bill.Id));

        using var context = database.Context();
        Assert.Empty(context.MedicalBills);
    }

    /// <summary>
    /// Mit der Rechnung verschwindet ihr Vorgang.
    /// </summary>
    /// <remarks>
    /// Die Nachführung läuft über die <em>vorhandenen</em> Rechnungen. Eine gelöschte käme in
    /// keiner Schleife mehr vor — ihr Vorgang stünde für immer offen und führte auf eine Seite,
    /// die es nicht mehr gibt. Genau dieselbe Falle wie beim gelöschten Beleg.
    /// </remarks>
    [Fact]
    public async Task Mit_der_Rechnung_verschwindet_ihr_Vorgang()
    {
        var bill = await CreateBillAsync(gross: 300m, ownShare: 0m);

        using (var context = database.Context())
        {
            var liste = await new TaskService(context, clock, new ObjectLabelService(context)).GetListAsync();
            Assert.Contains(liste.Items, i => i.SourceType == LinkTargetType.MedicalBill
                                              && i.SourceId == bill.Id);
        }

        Assert.True(await CreateService().DeleteAsync(bill.Id));

        using (var context = database.Context())
        {
            var liste = await new TaskService(context, clock, new ObjectLabelService(context)).GetListAsync();
            Assert.DoesNotContain(liste.Items, i => i.SourceType == LinkTargetType.MedicalBill
                                                    && i.SourceId == bill.Id);
        }
    }

    /// <summary>
    /// Hängt eine Buchung daran, wird nicht gelöscht.
    /// </summary>
    /// <remarks>
    /// Die Buchung bliebe auf dem Konto stehen, und nichts erklärte sie mehr. Für diesen Fall
    /// ist die Statuskette da.
    /// </remarks>
    [Fact]
    public async Task Eine_Rechnung_mit_zugeordneter_Buchung_wird_nicht_geloescht()
    {
        var bill = await CreateBillAsync(gross: 300m, ownShare: 0m);
        var buchung = AddIncome(300m, new DateOnly(2026, 8, 20), "Musterkasse");

        await CreateService().LinkPaymentAsync(bill.Id, new LinkPaymentRequest
        {
            TransactionId = buchung,
        });

        await Assert.ThrowsAsync<RuleViolationException>(
            () => CreateService().DeleteAsync(bill.Id));

        using var context = database.Context();
        Assert.Single(context.MedicalBills);
    }

    /// <summary>Der Beleg bleibt liegen; nur seine Verknüpfung geht.</summary>
    /// <remarks>
    /// Ein Blatt kann aus anderen Gründen abgelegt gehören. Was in der Ablage liegt, entscheidet
    /// die Ablage — nicht ein Vorgang, der daneben gelöscht wird.
    /// </remarks>
    [Fact]
    public async Task Der_Beleg_bleibt_und_verliert_nur_die_Verknuepfung()
    {
        var bill = await CreateBillAsync(gross: 300m, ownShare: 0m);
        int belegId;

        using (var context = database.Context())
        {
            var beleg = new Document
            {
                Title = "Arztrechnung",
                RelativePath = $"Gesundheit/{Guid.NewGuid():N}.pdf",
                FileName = "Arztrechnung.pdf",
                Extension = ".pdf",
                Area = DocumentArea.Health,
                DocumentDate = new DateOnly(2026, 7, 18),
                CreatedAt = clock.Now,
                UpdatedAt = clock.Now,
            };

            context.Documents.Add(beleg);
            context.SaveChanges();
            belegId = beleg.Id;

            context.DocumentLinks.Add(new DocumentLink
            {
                DocumentId = belegId,
                TargetType = LinkTargetType.MedicalBill,
                TargetId = bill.Id,
                CreatedAt = clock.Now,
            });

            context.SaveChanges();
        }

        Assert.True(await CreateService().DeleteAsync(bill.Id));

        using (var context = database.Context())
        {
            Assert.NotNull(context.Documents.SingleOrDefault(d => d.Id == belegId));
            Assert.Empty(context.DocumentLinks.Where(l => l.TargetType == LinkTargetType.MedicalBill));
        }
    }

    [Fact]
    public async Task Was_es_nicht_gibt_laesst_sich_nicht_loeschen()
        => Assert.False(await CreateService().DeleteAsync(4711));

    private MedicalBillService CreateService()
    {
        var context = database.Context();
        var labels = new ObjectLabelService(context);
        var paths = TestDatabase.PathService(root);
        var documents = new DocumentService(context, paths, labels, clock, new PdfPigTextReader(), NullLogger<DocumentService>.Instance);
        return new MedicalBillService(context, documents, clock);
    }

    // ── Dieselbe Rechnung ein zweites Mal ────────────────────────────────────

    /// <summary>
    /// Zweimal dieselbe Rechnung ist zweimal derselbe Eigenanteil am Jahresdeckel.
    /// </summary>
    /// <remarks>
    /// Der Abdruck der Datei schützt nicht: Ein zweiter Scan desselben Blattes ist eine andere
    /// Datei und kommt durch den Eingang. Danach stehen zwei Vorgänge über eine Rechnung, und
    /// beide sehen für sich genommen richtig aus.
    /// </remarks>
    [Fact]
    public async Task Dieselbe_Rechnung_wird_nicht_zweimal_erfasst()
    {
        await CreateBillAsync(gross: 128.40m, ownShare: 12.84m, billNumber: "RG-7781");

        var fehler = await Assert.ThrowsAsync<ArgumentException>(
            () => CreateBillAsync(gross: 128.40m, ownShare: 12.84m, billNumber: "RG-7781"));

        Assert.Contains("schon erfasst", fehler.Message);
        Assert.Contains("RG-7781", fehler.Message);
    }

    /// <summary>
    /// Derselbe Aussteller, anders geschrieben, ist derselbe Aussteller.
    /// </summary>
    /// <remarks>
    /// Zwei Lesedurchläufe desselben Briefkopfes liefern nicht zeichengleiche Namen. Hängte die
    /// Prüfung an der Großschreibung, ginge die Dublette genau dann durch, wenn sie aus einem
    /// zweiten Scan stammt — also in dem Fall, für den sie gebaut ist.
    /// </remarks>
    [Fact]
    public async Task Der_Aussteller_wird_ohne_Ruecksicht_auf_Grossschreibung_verglichen()
    {
        await CreateBillAsync(gross: 128.40m, ownShare: 12.84m, billNumber: "RG-7781");

        await Assert.ThrowsAsync<ArgumentException>(
            () => CreateBillAsync(
                gross: 128.40m, ownShare: 12.84m, billNumber: "RG-7781",
                provider: "dr. meyer, ZAHNARZT"));
    }

    /// <summary>
    /// Ohne Nummer wird nichts abgewiesen — ein Verdacht ist kein Grund.
    /// </summary>
    /// <remarks>
    /// Zwei Rechnungen desselben Hauses vom selben Tag über denselben Betrag sind möglich. Ohne
    /// Nummer trägt der Bestand nichts, woran sich eine Doppelung erkennen ließe, und eine
    /// Abweisung wäre eine Behauptung.
    /// </remarks>
    [Fact]
    public async Task Ohne_Nummer_wird_nichts_abgewiesen()
    {
        await CreateBillAsync(gross: 128.40m, ownShare: 12.84m);
        var zweite = await CreateBillAsync(gross: 128.40m, ownShare: 12.84m);

        Assert.True(zweite.Id > 0);
    }

    /// <summary>Dieselbe Nummer bei einem anderen Aussteller ist keine Dublette.</summary>
    /// <remarks>
    /// Rechnungsnummern vergibt jedes Haus für sich; „1“ oder „2026-1“ trifft sich leicht. Die
    /// Nummer allein identifiziert nichts.
    /// </remarks>
    [Fact]
    public async Task Dieselbe_Nummer_bei_anderem_Aussteller_geht_durch()
    {
        await CreateBillAsync(gross: 128.40m, ownShare: 12.84m, billNumber: "1");

        var andere = await CreateBillAsync(
            gross: 63m, ownShare: 6.30m, billNumber: "1", provider: "Musterklinik gGmbH");

        Assert.True(andere.Id > 0);
    }

    private async Task<MedicalBillDetailDto> CreateBillAsync(
        decimal gross, decimal ownShare, string? billNumber = null, DateTime? submittedAt = null,
        string provider = "Dr. Meyer, Zahnarzt")
    {
        var service = CreateService();
        var bill = await service.CreateAsync(new CreateMedicalBillRequest
        {
            Provider = provider,
            BillDate = new DateOnly(2026, 7, 18),
            BillNumber = billNumber,
            GrossAmount = gross,
            OwnShare = ownShare,
        });

        if (submittedAt is { } at)
        {
            using var context = database.Context();
            var entity = context.MedicalBills.Single(b => b.Id == bill.Id);
            entity.Status = MedicalBillStatus.Submitted;
            entity.SubmittedAt = at;
            context.SaveChanges();

            return (await CreateService().GetAsync(bill.Id))!;
        }

        return bill;
    }

    private int AddIncome(decimal amount, DateOnly date, string payee)
    {
        using var context = database.Context();
        var account = context.Accounts.FirstOrDefault();
        if (account is null)
        {
            account = new Account
            {
                Name = "Sparkasse Giro",
                ShortName = "Sparkasse",
                BankName = "Sparkasse",
                Kind = AccountKind.Checking,
                BalanceAsOf = new DateOnly(2026, 8, 23),
            };
            context.Accounts.Add(account);
            context.SaveChanges();
        }

        var transaction = new Transaction
        {
            BookingDate = date,
            Payee = payee,
            Kind = TransactionKind.Income,
            Amount = amount,
            AccountId = account.Id,
            CreatedAt = new DateTime(2026, 8, 23),
        };

        context.Transactions.Add(transaction);
        context.SaveChanges();
        return transaction.Id;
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
