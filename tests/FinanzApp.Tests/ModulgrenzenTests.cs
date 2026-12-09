using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Die Module, hinter denen nichts stand.
/// </summary>
/// <remarks>
/// <para>Fünf der elf Module waren leer — Wohnen, Steuern, Aufgaben, Auswertungen, System. Ein
/// Recht darauf zu vergeben bewirkte nichts; die Rechtetafel sagte das auch an der Zeile. Zwei
/// davon hatten aber durchaus einen Inhalt, er war nur nirgends eingehängt: die Immobilien und
/// die Vorgänge. Wer sie zudrehte, drehte nichts zu.</para>
/// <para>Eine haushaltsweite Sache ist dabei nichts Neues, sondern eine Ressource, die
/// <em>niemandem</em> gehört und <em>allen</em> offensteht. Die Kaskade aus Abschnitt 4
/// entscheidet dann über Modulrecht und Rolle — genau das, was hier gewollt ist.</para>
/// </remarks>
public sealed class ModulgrenzenTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int inhaberin;
    private readonly int mitglied;
    private int objekt;

    public ModulgrenzenTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");

        using var c = db.Context(haushalt);
        var a = Benutzer("Inhaberin", "inhaberin@example.invalid", HouseholdRole.Owner);
        var b = Benutzer("Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        c.Users.AddRange(a, b);
        c.SaveChanges();

        inhaberin = a.Id;
        mitglied = b.Id;

        var haus = new Property
        {
            HouseholdId = haushalt,
            Name = "Musterhaus",
            Kind = PropertyKind.House,
        };

        c.Properties.Add(haus);
        c.SaveChanges();
        objekt = haus.Id;

        c.PropertyShares.Add(new PropertyShare
        {
            HouseholdId = haushalt,
            PropertyId = objekt,
            UserId = inhaberin,
            Percent = 70m,
        });

        var vertrag = new Contract
        {
            HouseholdId = haushalt,
            Name = "Musterstrom",
            Provider = "Musterwerke",
            Amount = 0m,
            StartsOn = new DateOnly(2026, 1, 1),
        };

        c.Contracts.Add(vertrag);
        c.SaveChanges();

        c.ContractFacts.Add(new ContractFact
        {
            HouseholdId = haushalt,
            ContractId = vertrag.Id,
            Key = "grundpreis",
            Label = "Grundpreis",
            Kind = ContractFactKind.Money,
            Number = 0m,
        });

        c.Invoices.Add(new Invoice
        {
            HouseholdId = haushalt,
            ContractId = vertrag.Id,
            Subject = "Musterabrechnung",
            IssuedOn = new DateOnly(2026, 11, 2),
            DueOn = new DateOnly(2026, 11, 30),
            Amount = 0m,
            Status = InvoiceStatus.Open,
        });

        c.TaskItems.Add(new TaskItem
        {
            HouseholdId = haushalt,
            Title = "Grundsteuer anmelden",
            State = TaskState.Open,
            Source = TaskSource.Manual,
            CreatedAt = new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc),
        });

        c.SaveChanges();
    }

    public void Dispose() => db.Dispose();

    /// <summary>
    /// „Nichts“ auf Wohnen nimmt die Immobilie aus dem Blick.
    /// </summary>
    /// <remarks>
    /// Bis dahin war Wohnen ein Schalter ohne Draht: Die Immobilie stand haushaltsweit, und der
    /// Filter fragte für sie kein Modul. Wer das Modul zudrehte, bekam dieselbe Liste wie
    /// vorher.
    /// </remarks>
    [Fact]
    public void Ein_zugedrehtes_Wohnen_verbirgt_die_Immobilie()
    {
        using (var vorher = db.Context(haushalt, mitglied, HouseholdRole.Member))
        {
            Assert.Single(vorher.Properties);
        }

        Zudrehen(mitglied, AppModule.Wohnen);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Empty(c.Properties);

        // Ein Recht steht auf einen Namen. Die Inhaberin hat keines bekommen und sieht weiter.
        using var andere = db.Context(haushalt, inhaberin, HouseholdRole.Owner);
        Assert.Single(andere.Properties);
    }

    /// <summary>
    /// Wer das Haus nicht sieht, sieht auch nicht, wem es gehört.
    /// </summary>
    /// <remarks>
    /// Dieselbe Form wie die Lücken aus Abschnitt 7.5: Der Eigentumsanteil trägt Prozentsatz und
    /// eingebrachtes Eigenkapital und hängt <em>pflichtig</em> am Objekt. Bliebe er haushaltsweit,
    /// stünde der verborgene Besitz in der Nebentabelle offen da.
    /// </remarks>
    [Fact]
    public void Mit_dem_Haus_verschwinden_seine_Eigentumsanteile()
    {
        Zudrehen(mitglied, AppModule.Wohnen);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Empty(c.PropertyShares);
    }

    /// <summary>
    /// „Nichts“ auf Aufgaben nimmt die Vorgänge aus dem Blick.
    /// </summary>
    [Fact]
    public void Ein_zugedrehtes_Aufgaben_verbirgt_die_Vorgaenge()
    {
        using (var vorher = db.Context(haushalt, mitglied, HouseholdRole.Member))
        {
            Assert.Single(vorher.TaskItems);
        }

        Zudrehen(mitglied, AppModule.Aufgaben);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Empty(c.TaskItems);
    }

    /// <summary>
    /// „Nichts“ auf Verträge nimmt den Vertrag aus dem Blick.
    /// </summary>
    /// <remarks>
    /// Ein laufender Vertrag — Strom, Internet, Wartung — passte in keines der elf Module, die
    /// es gab. <em>Wohnen</em> wäre falsch gewesen: Ein Teil der Verträge hängt an der
    /// Immobilie, der Rest an nichts, und der Mobilfunkvertrag wäre mit dem Haus verschwunden.
    /// <em>Finanzen</em> hätte ihn mit Konto, Darlehen, Depot und Anschaffung in einen Schalter
    /// gelegt. Also ein eigenes Modul, angehängt wie die Versicherungen zuvor.
    /// </remarks>
    [Fact]
    public void Ein_zugedrehtes_Vertraege_verbirgt_den_Vertrag()
    {
        using (var vorher = db.Context(haushalt, mitglied, HouseholdRole.Member))
        {
            Assert.Single(vorher.Contracts);
        }

        Zudrehen(mitglied, AppModule.Vertraege);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Empty(c.Contracts);

        using var andere = db.Context(haushalt, inhaberin, HouseholdRole.Owner);
        Assert.Single(andere.Contracts);
    }

    /// <summary>
    /// Mit dem Vertrag verschwinden seine Kennzahlen.
    /// </summary>
    /// <remarks>
    /// Grundpreis und Arbeitspreis hängen pflichtig am Vertrag. Blieben sie haushaltsweit,
    /// stünden die Konditionen eines verborgenen Vertrags in der Nebentabelle offen da.
    /// </remarks>
    [Fact]
    public void Mit_dem_Vertrag_verschwinden_seine_Kennzahlen()
    {
        Zudrehen(mitglied, AppModule.Vertraege);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Empty(c.ContractFacts);
    }

    /// <summary>
    /// Die Rechnung steht hinter demselben Modul wie der Vertrag.
    /// </summary>
    /// <remarks>
    /// Eine Rechnung ist das, was ein Vertrag in Rechnung stellt. Die Händlerrechnung ohne
    /// Vertrag ist dieselbe Art Papier und läuft mit — sie an ein anderes Modul zu hängen
    /// hieße, den offenen Posten von dem zu trennen, aus dem er stammt.
    /// </remarks>
    [Fact]
    public void Ein_zugedrehtes_Vertraege_verbirgt_die_Rechnung()
    {
        using (var vorher = db.Context(haushalt, mitglied, HouseholdRole.Member))
        {
            Assert.Single(vorher.Invoices);
        }

        Zudrehen(mitglied, AppModule.Vertraege);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Empty(c.Invoices);
    }

    /// <summary>
    /// Einen Eigentumsanteil umzuhängen verlangt Verwalten.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Forderung stand da und lief ins Leere.</b> <c>PropertyShare</c> steht im
    /// Protokoll als Zeile, die selbst ein Recht ist — dieselbe Liste sagt dem Wächter, dass
    /// Verwalten nötig ist. Nur fragt der Wächter zuerst, <em>wer</em> über die Zeile bestimmt,
    /// und für den Eigentumsanteil bestimmte niemand. Die Antwort war leer, und die Prüfung
    /// wurde übersprungen, bevor die Stufe überhaupt zur Sprache kam.</para>
    /// <para>Wer schreiben durfte, konnte damit verschieben, wem das Haus gehört.</para>
    /// </remarks>
    [Fact]
    public void Einen_Eigentumsanteil_umzuhaengen_verlangt_Verwalten()
    {
        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);

        var anteil = c.PropertyShares.Single();
        anteil.UserId = mitglied;

        var absage = Assert.Throws<RuleViolationException>(() => c.SaveChanges());
        Assert.Contains("Verwalten", absage.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Den Prozentsatz zu ändern ist gewöhnliches Schreiben.
    /// </summary>
    /// <remarks>
    /// Die Grenze steht hier und nicht im Bauchgefühl: Ein Recht ist, <em>wer</em> in der Liste
    /// steht — hinzuzufügen, herauszunehmen, auf einen anderen Namen zu stellen. Wie hoch ein
    /// Anteil ist, ist eine Zahl über Eigentum und keine über Zugang, so wie ein Darlehensstand.
    /// Wer das zusammenzöge, verlangte für eine Korrektur am Kaufpreis dieselbe Stufe wie für
    /// das Verschenken des halben Hauses.
    /// </remarks>
    [Fact]
    public void Den_Prozentsatz_zu_aendern_ist_gewoehnliches_Schreiben()
    {
        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);

        c.PropertyShares.Single().Percent = 30m;
        c.SaveChanges();

        Assert.Equal(30m, c.PropertyShares.Single().Percent);
    }

    /// <summary>
    /// Ein Nur-Lesen-Zugang kann die Vorgänge öffnen, ohne dass es ihm abgewiesen wird.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Falle an diesem Schritt.</b> Die Vorgänge sind der einzige Bildschirm, bei
    /// dem das Lesen schreibt: Die Ableitung läuft vor jeder Liste und legt an, benennt um und
    /// schließt ab. Solange niemand über den Vorgang bestimmte, fiel das nicht auf. Seit er
    /// unter einem Modul steht, fragt der Wächter beim Speichern — und für einen Zugang mit
    /// <em>Lesen</em> ist die Antwort Nein.</para>
    /// <para>Im Demo-Haushalt sitzt ein Steuerbüro mit genau dieser Rolle. Ohne diese Prüfung
    /// hätte es die Seite als Absage gesehen, und zwar nicht immer, sondern genau dann, wenn
    /// gerade etwas abzuschließen war.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Nur_Lesen_Zugang_oeffnet_die_Vorgaenge_ohne_Absage()
    {
        // Ein Beleg mit offenen Werten wird ein Vorgang — und ist er fort, schließt ihn die
        // Ableitung beim nächsten Lesen. Genau dieses Schließen ist das Schreiben, das hier
        // auf das Leserecht trifft. Ohne diesen Aufbau liefe der Abgleich leer durch und die
        // Prüfung bewiese nichts.
        using (var vorbereiten = db.Context(haushalt, inhaberin, HouseholdRole.Owner))
        {
            var beleg = new Document
            {
                HouseholdId = haushalt,
                Title = "Statusreport",
                RelativePath = "Versicherungen/statusreport.pdf",
                FileName = "statusreport.pdf",
                Extension = ".pdf",
                Area = DocumentArea.Insurance,
                CreatedAt = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
                UpdatedAt = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
            };

            vorbereiten.Documents.Add(beleg);
            vorbereiten.SaveChanges();

            vorbereiten.DocumentExtractions.Add(new DocumentExtraction
            {
                HouseholdId = haushalt,
                DocumentId = beleg.Id,
                FieldKey = "feld",
                Label = "Feld",
                Value = "x",
                Confirmed = false,
                CreatedAt = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
            });

            vorbereiten.SaveChanges();

            await Vorgaenge(vorbereiten).GetListAsync();

            vorbereiten.Documents.Remove(vorbereiten.Documents.Single(d => d.Id == beleg.Id));
            vorbereiten.SaveChanges();
        }

        using var c = db.Context(haushalt, mitglied, HouseholdRole.ReadOnly);
        var liste = await Vorgaenge(c).GetListAsync();

        Assert.NotEmpty(liste.Items);
    }

    /// <summary>Der Vorgangsdienst an diesem Kontext.</summary>
    private static TaskService Vorgaenge(FinanzAppDbContext c)
        => new(c, TestDatabase.ClockAt(2026, 12, 8), new ObjectLabelService(c));

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Dreht einem Zugang ein Modul ganz zu — an der Tabelle, nicht über den Dienst.</summary>
    private void Zudrehen(int benutzer, AppModule modul)
    {
        using var c = db.Context(haushalt);

        c.ModulePermissions.Add(new ModulePermission
        {
            HouseholdId = haushalt,
            UserId = benutzer,
            Module = modul,
            Level = AccessLevel.None,
        });

        c.SaveChanges();
    }

    private User Benutzer(string name, string email, HouseholdRole rolle) => new()
    {
        HouseholdId = haushalt,
        Name = name,
        Email = email,
        Role = rolle,
        PasswordHash = "x",
        CreatedAt = new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc),
    };
}
