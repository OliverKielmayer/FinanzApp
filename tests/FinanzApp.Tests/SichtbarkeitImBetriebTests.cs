using System.Runtime.CompilerServices;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using FinanzApp.Api.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Was die Dienste wirklich herausgeben — Stufe 6.
/// </summary>
/// <remarks>
/// <para>Die bisherigen Prüfungen fragen den Abfragefilter. Der kann richtig stehen und
/// trotzdem wirkungslos sein: Es genügt ein Dienst, der an ihm vorbeiliest, und eine Liste, die
/// nicht aus der Tabelle kommt, an der die Einschränkung hängt. Darum wird hier nicht das
/// Modell befragt, sondern <see cref="DocumentService"/> und <see cref="ReportService"/> selbst
/// — mit demselben Aufbau, den die Schnittstelle benutzt.</para>
/// <para><b>Drei Lücken aus Abschnitt 7.5 sind dafür geschlossen worden:</b> Überweisungen
/// eines Kontos, der ausgelesene Inhalt eines Belegs und seine Verknüpfungen hängen jetzt an
/// der Sache, zu der sie gehören. Vorher sah sie jeder im Haushalt — der Beleg war auf „nur
/// ich“ gestellt, sein ausgelesenes Datum und sein Betrag standen trotzdem für alle da.</para>
/// </remarks>
public sealed class SichtbarkeitImBetriebTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly string ablage = Path.Combine(
        Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly int haushalt;
    private readonly int eigner;
    private readonly int mitglied;

    private int privaterBeleg;
    private int offenerBeleg;
    private int privatesKonto;

    public SichtbarkeitImBetriebTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");

        using var c = db.Context(haushalt);
        var a = Benutzer("Eigner", "eigner@example.invalid", HouseholdRole.Owner);
        var b = Benutzer("Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        c.Users.AddRange(a, b);
        c.SaveChanges();

        eigner = a.Id;
        mitglied = b.Id;

        Aufbauen();
    }

    public void Dispose()
    {
        db.Dispose();

        if (Directory.Exists(ablage))
        {
            Directory.Delete(ablage, recursive: true);
        }
    }

    // ── Die Suche ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Suche zeigt den privaten Beleg eines anderen nicht — auch nicht über seinen Inhalt.
    /// </summary>
    /// <remarks>
    /// Beide Wege in einer Prüfung: über den Titel und über den ausgelesenen Volltext. Der
    /// zweite ist der unauffälligere — wer nach einem Wort sucht, das nur im Text steht,
    /// bekäme sonst einen Treffer auf einen Beleg, den er nicht öffnen darf, und der Titel
    /// stünde im Suchergebnis.
    /// </remarks>
    [Fact]
    public async Task Die_Suche_zeigt_den_privaten_Beleg_eines_anderen_nicht()
    {
        var seins = await Belege(eigner).SearchAsync("Prüfwort", CancellationToken.None);
        Assert.Equal(2, seins.Documents.Count);

        var fremd = await Belege(mitglied).SearchAsync("Prüfwort", CancellationToken.None);
        var gefunden = Assert.Single(fremd.Documents);
        Assert.Equal("Offener Beleg", gefunden.Title);
    }

    /// <summary>
    /// Der private Beleg eines anderen lässt sich auch nicht öffnen.
    /// </summary>
    /// <remarks>
    /// Die Vorschau holt die Datei über ihre Kennung, nicht über eine Liste — wer die Kennung
    /// errät, geht an jeder Liste vorbei. Beide Hälften: Der Eigner bekommt sie, der andere
    /// nicht.
    /// </remarks>
    [Fact]
    public async Task Der_private_Beleg_eines_anderen_laesst_sich_nicht_oeffnen()
    {
        var seins = await Belege(eigner).OpenAsync(privaterBeleg, ct: CancellationToken.None);
        Assert.NotNull(seins);
        await seins.Value.Content.DisposeAsync();

        Assert.Null(await Belege(mitglied).OpenAsync(privaterBeleg, ct: CancellationToken.None));
    }

    // ── Was an einer eingeschränkten Sache hängt ───────────────────────────────────────────

    /// <summary>
    /// Der ausgelesene Inhalt eines privaten Belegs steht nicht für alle da.
    /// </summary>
    /// <remarks>
    /// <para>Einer der Befunde aus Abschnitt 7.5, jetzt geschlossen. Der Beleg war seit jeher
    /// eingeschränkt; was aus ihm herausgelesen wurde — Betrag, Datum, Vertragsnummer — lag
    /// daneben in einer haushaltsweiten Tabelle. Wer sie las, brauchte den Beleg nicht.</para>
    /// <para>Dasselbe für die Verknüpfungen: Woran ein Beleg hängt, sagt für sich schon etwas
    /// über ihn.</para>
    /// </remarks>
    [Fact]
    public void Was_aus_einem_privaten_Beleg_gelesen_wurde_bleibt_bei_ihm()
    {
        using (var seins = Als(eigner))
        {
            Assert.Equal(2, seins.DocumentExtractions.Count());
            Assert.Equal(2, seins.DocumentLinks.Count());
        }

        using var fremd = Als(mitglied);
        Assert.Equal(offenerBeleg, fremd.DocumentExtractions.Single().DocumentId);
        Assert.Equal(offenerBeleg, fremd.DocumentLinks.Single().DocumentId);
    }

    /// <summary>
    /// Die Überweisungen eines privaten Kontos stehen nicht für alle da.
    /// </summary>
    /// <remarks>
    /// Derselbe Befund an der anderen Stelle. Eine Überweisung nennt Empfänger, Betrag und
    /// Zweck — und das Konto, das sie verlassen hat.
    /// </remarks>
    [Fact]
    public void Die_Ueberweisungen_eines_privaten_Kontos_bleiben_bei_ihm()
    {
        using (var seins = Als(eigner))
        {
            Assert.Single(seins.Accounts);
            Assert.Single(seins.BankTransfers);
        }

        using var fremd = Als(mitglied);
        Assert.Empty(fremd.Accounts);
        Assert.Empty(fremd.BankTransfers);
    }

    // ── Die Auswertung ────────────────────────────────────────────────────────

    /// <summary>
    /// Die Ausgaben eines privaten Kontos stehen in keiner Auswertung — auch nicht summiert.
    /// </summary>
    /// <remarks>
    /// Die stillste Art, etwas zu verraten: nicht die Buchung zeigen, sondern ihren Betrag in
    /// einer Summe mitlaufen lassen. Zwei Augenpaare in einer Prüfung, denn eine Summe allein
    /// sähe richtig aus, auch wenn sie für beide gleich falsch wäre.
    /// </remarks>
    [Fact]
    public async Task Die_Ausgaben_eines_privaten_Kontos_stehen_in_keiner_Auswertung()
    {
        using (var c = db.Context(haushalt))
        {
            var sparte = new Category { Name = "Prüfsparte", Direction = CategoryDirection.Expense };
            c.Categories.Add(sparte);
            c.SaveChanges();

            c.Transactions.Add(new Transaction
            {
                AccountId = privatesKonto,
                CategoryId = sparte.Id,
                BookingDate = DateOnly.FromDateTime(new DateTime(2026, 12, 1)),
                Payee = "Prüfempfänger",
                Kind = TransactionKind.Expense,
                Amount = -600m,
                CreatedAt = new DateTime(2026, 12, 1),
            });
            c.SaveChanges();
        }

        var seins = await db.Reports(TestDatabase.ClockAt(2026, 12, 8), ablage, eigner)
            .GetCostTrendAsync(new CostTrendRequest(), CancellationToken.None);
        Assert.Equal(600m, seins.Total);

        var fremd = await db.Reports(TestDatabase.ClockAt(2026, 12, 8), ablage, mitglied)
            .GetCostTrendAsync(new CostTrendRequest(), CancellationToken.None);
        Assert.Equal(0m, fremd.Total);
    }

    // ── Dass nichts an der Einordnung vorbeiliest ──────────────────────────────────────────

    /// <summary>
    /// Nur die benannten Stellen lesen am Filter vorbei.
    /// </summary>
    /// <remarks>
    /// <para><c>IgnoreQueryFilters</c> hebt die ganze Einordnung auf. Das ist an wenigen Stellen
    /// richtig — beim Einrichten, in Hintergrunddiensten und im Wächter selbst, der ja gerade
    /// erst entscheidet, wer etwas sehen darf. Überall sonst ist es das Ende jeder
    /// Einschränkung, und es fällt niemandem auf: Die Abfrage läuft, sie gibt nur mehr zurück
    /// als sie darf.</para>
    /// <para>Darum steht die Liste hier namentlich. Wer eine neue Stelle einbaut, macht diese
    /// Prüfung rot und muss sagen, warum sie dazugehört. Gezählt wird im Quelltext und nicht im
    /// Modell — ein Aufruf hinterlässt nichts, was sich später noch befragen ließe.</para>
    /// </remarks>
    [Fact]
    public void Nur_die_benannten_Stellen_lesen_am_Filter_vorbei()
    {
        var wurzel = Quellwurzel();
        var gefunden = new SortedDictionary<string, int>(StringComparer.Ordinal);

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.cs", SearchOption.AllDirectories))
        {
            var treffer = File.ReadLines(datei).Count(z => z.Contains("IgnoreQueryFilters"));

            if (treffer > 0)
            {
                gefunden[Path.GetRelativePath(wurzel, datei).Replace('\\', '/')] = treffer;
            }
        }

        Assert.Equal(
            new SortedDictionary<string, int>(StringComparer.Ordinal)
            {
                // Richtet den Bestand ein. Dabei ist niemand angemeldet, und der Filter ließe
                // nichts durch, woran sich anknüpfen ließe.
                ["Data/SeedData.cs"] = 3,
                ["Data/ExtensionSeedData.cs"] = 12,

                // Entscheidet gerade erst, wer etwas darf — er muss die Sache sehen, über die
                // er urteilt, sonst hielte er jede fremde für nicht vorhanden. Elf seit dem
                // 08.12.2026 — Immobilie und Vorgang kamen als Ressourcen dazu —, dreizehn seit
                // dem 09.12.2026 mit Vertrag und Rechnung, vierzehn mit der Anlage im Haus
                // und fünfzehn mit der Steuerakte.
                ["Data/Zugriffswaechter.cs"] = 15,

                // Zählt für den Inhaber, wie viele Konten jedes Mitglied sieht. Über die
                // sichtbaren gerechnet stünde dort, was der Betrachter sieht, nicht das
                // Mitglied.
                ["Application/HouseholdService.cs"] = 1,

                // Hintergrunddienste ohne Anmeldung: Sie holen die Haushalte, für die gerechnet
                // wird. Haushalte tragen selbst keine Einschränkung.
                ["Infrastructure/QuoteRefreshWorker.cs"] = 1,
                ["Infrastructure/QuoteStartup.cs"] = 1,

                // Das Vorablesen im Posteingang, aus demselben Grund und mit derselben
                // Schranke wie der Kursabruf: Gelesen wird ohne Filter allein die Liste der
                // Haushalte. Danach bekommt jeder seinen eigenen Kontext mit gesetztem
                // Haushalt, und von da an gilt der Filter wieder. Stünde die Ausnahme eine
                // Zeile weiter, schlüge ein Dienst ohne Anmeldung fremde Belege auf.
                ["Infrastructure/InboxReadWorker.cs"] = 1,

                // Der Postfachabruf, und hier liegt es anders als bei den Kursen: Ein
                // Mailkonto <em>trägt</em> eine Einschränkung — es gehört einem Menschen,
                // nicht dem Haushalt. Ohne Filter gelesen wird allein die Liste, und von
                // jedem Konto nur, wem es gehört. Gearbeitet wird danach je Konto mit
                // gesetztem Haushalt <em>und</em> gesetztem Benutzer, also wieder unter dem
                // Filter. Die Ausnahme endet in dieser einen Zeile; stünde sie eine Zeile
                // weiter, läse ein Dienst ohne Anmeldung fremde Post.
                ["Infrastructure/MailFetchWorker.cs"] = 1,

                // Nur im Text einer Bemerkung: „Hier steht deshalb kein IgnoreQueryFilters.“
                ["Application/ReportService.cs"] = 1,

                // Liest <em>eine</em> Sache zurück, unmittelbar nachdem der Angemeldete sie
                // selbst geändert hat — und nur, weil derselbe Handgriff sie ihm genommen haben
                // kann: Wer einen fremden Vertrag verschließt, sieht ihn danach nicht mehr. Der
                // Haushalt steht in derselben Abfrage ausgeschrieben; aufgehoben ist nur die
                // Einordnung innerhalb des eigenen Haushalts, und auch die erst, nachdem der
                // Wächter die Änderung durchgelassen hat.
                ["Application/FreigabeService.cs"] = 1,

                // Beantwortet für einen abgeleiteten Vorgang, wie seine Quelle dasteht:
                // vorhanden, verborgen oder fort. Ein Blick <em>nur</em> durch den Filter
                // beantwortet das nicht — er sagt zu beidem dasselbe, und die beiden Antworten
                // sind entgegengesetzt: Der Vorgang zu einem gelöschten Beleg soll bleiben, der
                // zu einer fremden, privaten Sache muss weg. Der Haushalt steht in derselben
                // Abfrage ausgeschrieben, gelesen wird nur <c>Any</c>, und das Ergebnis wird
                // ausschließlich zum Verbergen benutzt, nie zum Zeigen. Zwei Zeilen: der
                // Aufruf und die Bemerkung darüber, die ihn beim Namen nennt.
                ["Application/ObjectLabelService.cs"] = 2,
            },
            gefunden);
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Ordner <c>src/FinanzApp.Api</c>, von dieser Prüfdatei aus gesucht.
    /// </summary>
    /// <remarks>
    /// Gesucht wird vom Pfad <em>dieser Datei</em> aus und nicht vom Ausgabeordner: Der liegt
    /// bei einem Lauf neben der laufenden Anwendung irgendwo im Zwischenspeicher, und von dort
    /// führt kein Weg zurück zum Quelltext.
    /// </remarks>
    private static string Quellwurzel([CallerFilePath] string hier = "")
    {
        var ordner = new DirectoryInfo(Path.GetDirectoryName(hier) ?? AppContext.BaseDirectory);

        while (ordner is not null)
        {
            var kandidat = Path.Combine(ordner.FullName, "src", "FinanzApp.Api");

            if (Directory.Exists(kandidat))
            {
                return kandidat;
            }

            ordner = ordner.Parent;
        }

        throw new DirectoryNotFoundException(
            $"src/FinanzApp.Api nicht gefunden — gesucht ab {hier} aufwärts.");
    }

    /// <summary>
    /// Der abgeleitete Vorgang verrät die private Arztrechnung nicht.
    /// </summary>
    /// <remarks>
    /// <para>Dieselbe Form wie die drei Lücken aus 7.5, eine Ebene weiter: Die Rechnung selbst
    /// ist eingeschränkt, der Dienst liest sie durch den Filter — und schreibt daraus einen
    /// Vorgang, der <em>haushaltsweit</em> liegt und den Namen der Praxis im Titel trägt.</para>
    /// <para>Die Ableitung läuft vor jedem Lesen der Liste, als der Lesende. Es genügt also,
    /// dass der Eigentümer seine Vorgänge einmal öffnet; danach steht der Vorgang für alle da.
    /// Der Filter an der Rechnung stimmt, und trotzdem ist sie verraten.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_abgeleiteter_Vorgang_verraet_die_private_Arztrechnung_nicht()
    {
        // Der Eigentümer öffnet seine Liste. Dabei leitet der Dienst die Vorgänge aus dem
        // Bestand ab — und sieht dabei seine eigene, private Rechnung.
        await Vorgaenge(eigner).GetListAsync();

        var fremd = await Vorgaenge(mitglied).GetListAsync();

        var verraeter = fremd.Items
            .Where(v => (v.Title + " " + v.Detail).Contains("Prüfpraxis", StringComparison.Ordinal))
            .Select(v => v.Title)
            .ToList();

        Assert.True(
            verraeter.Count == 0,
            "Das Mitglied sieht einen Vorgang zur privaten Arztrechnung: "
                + string.Join(", ", verraeter));
    }

    /// <summary>
    /// Ein Fremder, der die Liste öffnet, hakt keinen fremden Vorgang ab.
    /// </summary>
    /// <remarks>
    /// <para><b>Älter als die Sichtbarkeit der Vorgänge und von ihr nicht erfasst.</b> Dort ging
    /// es ums Zeigen; hier schreibt der Abgleich. Geschlossen wird bei den Belegen über die
    /// vorhandenen Vorgänge und nicht über die Belege — richtig, denn ein gelöschter Beleg
    /// käme in keiner Schleife über Belege mehr vor, und sein Vorgang bliebe für immer offen.
    /// Nur fragt diese Schleife durch den Lesefilter, und der sagt zu „gelöscht“ und „nicht für
    /// dich“ dasselbe.</para>
    /// <para>Es genügte also, dass ein Mitglied die Vorgänge einmal öffnet: Der Vorgang zum
    /// privaten Beleg des Eigners stand danach auf erledigt — und erledigt bleibt er, denn eine
    /// erledigte Aufgabe wird nicht wiederbelebt. Der Eigner verlor sie, ohne dass jemand etwas
    /// anklickte.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_fremder_Blick_hakt_den_eigenen_Vorgang_nicht_ab()
    {
        using (var c = Als(eigner))
        {
            c.DocumentExtractions.Add(new DocumentExtraction
            {
                HouseholdId = haushalt,
                DocumentId = privaterBeleg,
                FieldKey = "feld",
                Label = "Feld",
                Value = "x",
                Confirmed = false,
                CreatedAt = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
            });

            c.SaveChanges();
        }

        var meiner = Assert.Single(
            (await Vorgaenge(eigner).GetListAsync()).Items,
            v => v.Source == TaskSource.DocumentValuesOpen);

        Assert.Equal(TaskState.Open, meiner.State);

        // Das Mitglied sieht den Beleg nicht — und soll daraus nichts schließen.
        await Vorgaenge(mitglied).GetListAsync();

        var danach = Assert.Single(
            (await Vorgaenge(eigner).GetListAsync()).Items,
            v => v.Source == TaskSource.DocumentValuesOpen);

        Assert.Equal(TaskState.Open, danach.State);
    }

    private FinanzAppDbContext Als(int benutzer)
        => db.Context(haushalt, benutzer, HouseholdRole.Member);

    private DocumentService Belege(int benutzer)
    {
        var c = Als(benutzer);

        return new DocumentService(
            c, TestDatabase.PathService(ablage), new ObjectLabelService(c),
            TestDatabase.ClockAt(2026, 12, 8), new PdfPigTextReader(),
            NullLogger<DocumentService>.Instance);
    }

    private TaskService Vorgaenge(int benutzer)
    {
        // Derselbe Kontext für beide: Der Dienst fragt über die Zuordnung, und die muss durch
        // dieselbe Tür sehen wie er.
        var c = Als(benutzer);

        return new TaskService(c, TestDatabase.ClockAt(2026, 12, 8), new ObjectLabelService(c));
    }

    private User Benutzer(string name, string email, HouseholdRole rolle) => new()
    {
        HouseholdId = haushalt,
        Name = name,
        Email = email,
        PasswordHash = "nicht geprüft",
        Role = rolle,
        CreatedAt = new DateTime(2026, 1, 1),
    };

    /// <summary>
    /// Zwei Belege und ein privates Konto, samt allem, was daran hängt.
    /// </summary>
    /// <remarks>
    /// Der private Beleg trägt das Suchwort im Titel <em>und</em> im Volltext, der offene nur im
    /// Volltext — sonst zeigte die Suchprüfung nicht, dass beide Wege zugehalten sind.
    /// </remarks>
    private void Aufbauen()
    {
        Directory.CreateDirectory(ablage);

        using var c = db.Context(haushalt);

        var privat = Beleg("Prüfwort im Titel", DocumentSharing.Private, eigner);
        var offen = Beleg("Offener Beleg", DocumentSharing.Household, eigner);
        c.Documents.AddRange(privat, offen);

        var konto = new Account
        {
            Name = "Privatkonto", ShortName = "Priv", BankName = "Prüfbank",
            Kind = AccountKind.Checking, BalanceAsOf = new DateOnly(2026, 1, 1),
            OwnerUserId = eigner, Sharing = SharingMode.Private,
        };
        c.Accounts.Add(konto);

        // Ohne Betrag, wie der Beleg daneben: Der Zahlencheck vor jedem Push vergleicht jede
        // neue Zeile mit dem echten Bestand. Für die Frage hier spielt die Summe keine Rolle —
        // der abgeleitete Vorgang trägt den Namen des Anbieters, nicht den Betrag.
        c.MedicalBills.Add(new MedicalBill
        {
            Provider = "Prüfpraxis",
            BillDate = new DateOnly(2026, 11, 2),
            Status = MedicalBillStatus.Recorded,
            OwnerUserId = eigner,
            Sharing = SharingMode.Private,
        });

        c.SaveChanges();

        privaterBeleg = privat.Id;
        offenerBeleg = offen.Id;
        privatesKonto = konto.Id;

        foreach (var beleg in new[] { privat, offen })
        {
            File.WriteAllText(Path.Combine(ablage, beleg.FileName), "Prüfwort");

            c.DocumentExtractions.Add(new DocumentExtraction
            {
                // Bewusst kein Betrag: Der Zahlencheck vor jedem Push vergleicht jede neue
                // Zeile mit dem echten Bestand, und ein erfundener Betrag trifft dort früher
                // oder später zufällig etwas. Ein Treffer, den man jedes Mal wegwinkt, ist
                // schlimmer als keiner.
                DocumentId = beleg.Id, FieldKey = "vertragsnummer", Label = "Vertragsnummer",
                Value = "PRÜF-XXXX", Confirmed = true, CreatedAt = new DateTime(2026, 12, 8),
            });

            c.DocumentLinks.Add(new DocumentLink
            {
                DocumentId = beleg.Id, TargetType = LinkTargetType.Account,
                TargetId = konto.Id, CreatedAt = new DateTime(2026, 12, 8),
            });
        }

        c.BankTransfers.Add(new BankTransfer
        {
            AccountId = konto.Id, ReceiverName = "Prüfempfänger",
            ReceiverIban = "DE00000000000000000000", Amount = 1m,
            Purpose = "Prüfzweck", CreatedAt = new DateTime(2026, 12, 8),
        });

        c.SaveChanges();
    }

    private Document Beleg(string titel, DocumentSharing freigabe, int? eigentuemer) => new()
    {
        Title = titel,
        RelativePath = titel + ".txt",
        FileName = titel + ".txt",
        Extension = ".txt",
        Area = DocumentArea.Other,
        Sharing = freigabe,
        OwnerUserId = eigentuemer,
        ContentText = "Prüfwort im Volltext",
        CreatedAt = new DateTime(2026, 12, 8),
    };
}
