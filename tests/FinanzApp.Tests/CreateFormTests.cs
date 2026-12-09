using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Die Anlege-Flows. Geprüft wird, was der Handoff ausdrücklich verlangt: die Validierung nennt
/// das fehlende Feld beim Namen, doppelte Anlage wird abgelehnt, und jeder Flow schreibt
/// wirklich — kein Formular, das nur so tut.
/// </summary>
public sealed class CreateFormTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 8, 23);

    private readonly string root = Path.Combine(
        Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private CreateFormService Service() => Service(database);

    private CreateFormService Service(TestDatabase db)
    {
        var context = db.Context();
        var paths = TestDatabase.PathService(root);
        var labels = new ObjectLabelService(context);
        var documents = new DocumentService(
            context, paths, labels, clock,
            new PdfPigTextReader(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DocumentService>.Instance);

        return new CreateFormService(
            context, clock, documents, new ObjectLabelService(context),
            new NoPolicyDocumentAnalyzer());
    }

    [Fact]
    public async Task Fehlendes_Pflichtfeld_wird_beim_Namen_genannt()
    {
        var result = await Service().CreateAsync(CreateObjectType.Protection, new Dictionary<string, string?>
        {
            ["kind"] = nameof(PolicyKind.HouseholdContents),
            // Versicherer fehlt
            ["premium"] = "156",
        });

        Assert.False(result.Ok);
        Assert.Equal("provider", result.FieldKey);
        Assert.Equal("Versicherer fehlt", result.Message);
    }

    [Fact]
    public async Task Die_Meldung_nennt_das_erste_fehlende_Feld_der_Reihenfolge_nach()
    {
        // Art steht vor Versicherer im Formular, also wird sie zuerst bemängelt.
        var result = await Service().CreateAsync(CreateObjectType.Protection, new Dictionary<string, string?>());

        Assert.False(result.Ok);
        Assert.Equal("kind", result.FieldKey);
        Assert.Equal("Art fehlt", result.Message);
    }

    /// <summary>
    /// Der Bankzugang geht durch das Formular und kommt auch wieder heraus.
    /// </summary>
    /// <remarks>
    /// <para>Diese Felder sind nur Verdrahtung — ein Schlüssel im Formular, einer beim
    /// Anlegen, einer beim Ändern, einer beim Zurücklesen. Genau deshalb gehören sie geprüft:
    /// Ein Tippfehler in einem der vier fällt niemandem auf. Der Benutzer trägt ein, speichert,
    /// und nichts geschieht; am Konto steht weiter nichts, und beim Abruf fehlt ein Wert, den
    /// er zu kennen glaubt.</para>
    /// <para>Die BIC ist dabei der jüngste und teuerste Zuwachs: Ohne sie weist die Bank die
    /// Saldenabfrage ab, und ihre Meldung nennt nur ein fehlendes Mussfeld.</para>
    /// </remarks>
    [Fact]
    public async Task Der_Bankzugang_ueberlebt_Anlegen_Lesen_und_Aendern()
    {
        var angelegt = await Service().CreateAsync(CreateObjectType.Account, new Dictionary<string, string?>
        {
            ["kind"] = "checking",
            ["bank"] = "Musterbank",
            ["opening"] = "0,00",
            ["asOf"] = "2026-08-01",
            ["blz"] = "99999999",
            ["bic"] = "MUSTDEFFXXX",
            ["fintsUrl"] = "https://banking.example.test/fints30",
            ["fintsUser"] = "mustermann1",
            ["fintsTan"] = "921",
        });

        Assert.True(angelegt.Ok);
        var id = angelegt.Id!.Value;

        using (var context = database.Context())
        {
            var konto = context.Accounts.Single(a => a.Id == id);
            Assert.Equal("99999999", konto.Blz);
            Assert.Equal("MUSTDEFFXXX", konto.Bic);
            Assert.Equal(921, konto.FinTsTanMethod);
        }

        // Zurückgelesen: Das Bearbeiten-Formular muss die Werte mitbringen, sonst löscht das
        // nächste Speichern sie.
        var formular = await Service().GetFormAsync(CreateObjectType.Account, id);
        Assert.NotNull(formular);
        Assert.Equal("MUSTDEFFXXX", formular!.Values.GetValueOrDefault("bic"));
        Assert.Equal("99999999", formular.Values.GetValueOrDefault("blz"));

        // Und geändert bleibt geändert.
        var geaendert = await Service().UpdateAsync(CreateObjectType.Account, id,
            new Dictionary<string, string?>(formular.Values) { ["bic"] = "ANDRDEFFXXX" });

        Assert.True(geaendert.Ok);

        using (var context = database.Context())
        {
            Assert.Equal("ANDRDEFFXXX", context.Accounts.Single(a => a.Id == id).Bic);
        }
    }

    [Fact]
    public async Task Konto_wird_wirklich_angelegt_und_ist_danach_waehlbar()
    {
        var created = await Service().CreateAsync(CreateObjectType.Account, new Dictionary<string, string?>
        {
            ["kind"] = "checking",
            ["bank"] = "Volksbank",
            ["opening"] = "1.234,56",
            ["asOf"] = "2026-08-01",
        });

        Assert.True(created.Ok);

        using (var context = database.Context())
        {
            var account = Assert.Single(context.Accounts);
            Assert.Equal("Volksbank Giro", account.Name);
            Assert.Equal(1234.56m, account.OpeningBalance);
            Assert.Equal(new DateOnly(2026, 8, 1), account.BalanceAsOf);
        }

        // Und es steht sofort in der Vertragsanlage zur Auswahl — der Handoff verlangt genau das.
        var contractForm = await Service().GetFormAsync(CreateObjectType.Contract);
        var accountField = contractForm!.Fields.Single(f => f.Key == "account");
        Assert.Contains(accountField.Options!, o => o.Label == "Volksbank Giro");
    }

    [Fact]
    public async Task Zweites_Budget_auf_dieselbe_Kategorie_wird_abgelehnt()
    {
        int categoryId;
        using (var context = database.Context())
        {
            var category = new Category { Name = "Lebensmittel", Direction = CategoryDirection.Expense };
            context.Categories.Add(category);
            context.SaveChanges();
            categoryId = category.Id;
        }

        var values = new Dictionary<string, string?>
        {
            ["category"] = categoryId.ToString(),
            ["amount"] = "600",
        };

        Assert.True((await Service().CreateAsync(CreateObjectType.Budget, values)).Ok);

        var second = await Service().CreateAsync(CreateObjectType.Budget, values);

        Assert.False(second.Ok);
        Assert.Equal("category", second.FieldKey);
        Assert.Equal("Budget für Lebensmittel besteht bereits", second.Message);
    }

    [Fact]
    public async Task Quartalsbudget_wird_auf_den_Monat_heruntergerechnet()
    {
        int categoryId;
        using (var context = database.Context())
        {
            var category = new Category { Name = "Kleidung", Direction = CategoryDirection.Expense };
            context.Categories.Add(category);
            context.SaveChanges();
            categoryId = category.Id;
        }

        await Service().CreateAsync(CreateObjectType.Budget, new Dictionary<string, string?>
        {
            ["category"] = categoryId.ToString(),
            ["amount"] = "900",
            ["period"] = nameof(PeriodScope.Quarter),
        });

        using var check = database.Context();
        var budget = Assert.Single(check.Budgets);
        Assert.Equal(300m, budget.PlannedPerMonth);
        Assert.Equal(PeriodScope.Quarter, budget.Period);
    }

    [Fact]
    public async Task Depot_im_Kontoformular_legt_kein_Konto_an()
    {
        // Der Handoff: „Depot“ im Konto-Formular verweist auf den Depot-Flow.
        var form = await Service().GetFormAsync(CreateObjectType.Account);
        var depotOption = form!.Fields.Single(f => f.Key == "kind").Options!.Single(o => o.Value == "depot");

        Assert.Equal("/neu/depot", depotOption.RedirectTo);

        var result = await Service().CreateAsync(CreateObjectType.Account, new Dictionary<string, string?>
        {
            ["kind"] = "depot",
            ["bank"] = "finanzen.net ZERO",
            ["opening"] = "0",
            ["asOf"] = "2026-08-01",
        });

        Assert.False(result.Ok);
        using var check = database.Context();
        Assert.Empty(check.Accounts);
    }

    [Fact]
    public async Task Vorsorgevertrag_traegt_seinen_Wert_und_Stichtag()
    {
        var result = await Service().CreateAsync(CreateObjectType.Pension, new Dictionary<string, string?>
        {
            ["kind"] = nameof(PolicyKind.Riester),
            ["provider"] = "Musterkasse",
            ["value"] = "8.715,60",
            ["asOf"] = "2025-12-31",
        });

        Assert.True(result.Ok);

        using var check = database.Context();
        var policy = Assert.Single(check.Policies);
        Assert.True(policy.IsCapitalForming);
        Assert.Equal(8715.60m, policy.AssetValue);
        Assert.Equal(new DateOnly(2025, 12, 31), policy.ValuationDate);
    }

    /// <summary>
    /// Der Vertragsbeginn kommt an — in beiden Formularen.
    /// </summary>
    /// <remarks>
    /// <para><b>Der Befund vom 09.12.2026.</b> <c>Policy.StartsOn</c> stand in der Datenbank,
    /// die Oberfläche zeigte es an („seit …" oder „Beginn offen"), und geschrieben hat es
    /// niemand: In der echten Ablage trug es keiner von zwölf Verträgen. Der Steuerbericht
    /// leitet daraus die wählbaren Jahre ab und bot deshalb nur das laufende an.</para>
    /// <para>Beide Formulare, weil die steuerlich abzugsfähigen Arten sich auf beide verteilen:
    /// Rente, Riester und bAV sind Vorsorge, Kranken, Berufsunfähigkeit und Risikoleben sind
    /// Absicherung.</para>
    /// </remarks>
    [Theory]
    [InlineData(CreateObjectType.Pension, nameof(PolicyKind.Riester))]
    [InlineData(CreateObjectType.Protection, nameof(PolicyKind.DisabilityInsurance))]
    public async Task Der_Vertragsbeginn_kommt_in_beiden_Formularen_an(
        CreateObjectType art, string vertragsart)
    {
        var result = await Service().CreateAsync(art, new Dictionary<string, string?>
        {
            ["kind"] = vertragsart,
            ["provider"] = "Musterkasse",
            ["premium"] = "42",
            ["startsOn"] = "2019-03-14",

            // Pflicht im Vorsorgeformular, im Absicherungsformular gibt es die Felder nicht.
            // Ein ueberzaehliger Wert stoert dort nicht — geprueft wird, was ankommt.
            ["value"] = "1.000",
            ["asOf"] = "2025-12-31",
            ["interval"] = nameof(PremiumInterval.Monthly),
        });

        Assert.True(result.Ok, result.Message);

        using var check = database.Context();
        Assert.Equal(new DateOnly(2019, 3, 14), Assert.Single(check.Policies).StartsOn);
    }

    /// <summary>Ohne Angabe bleibt der Beginn offen — und behauptet nichts.</summary>
    /// <remarks>
    /// Ein geratener Beginn wäre schlimmer als keiner: Er öffnete im Steuerbericht Jahre, für
    /// die nichts spricht, und niemand sähe der Zahl an, dass sie erfunden ist.
    /// </remarks>
    [Fact]
    public async Task Ohne_Angabe_bleibt_der_Vertragsbeginn_offen()
    {
        await Service().CreateAsync(CreateObjectType.Pension, new Dictionary<string, string?>
        {
            ["kind"] = nameof(PolicyKind.Riester),
            ["provider"] = "Musterkasse",
            ["value"] = "1.000",
            ["asOf"] = "2025-12-31",
        });

        using var check = database.Context();
        Assert.Null(Assert.Single(check.Policies).StartsOn);
    }

    /// <summary>Ein Beginn nach dem Ende wird abgewiesen.</summary>
    /// <remarks>
    /// Und nicht stillschweigend verworfen: Der Bericht rechnet die Monate aus Beginn und Ende,
    /// und eine verdrehte Spanne ergäbe null Monate — eine Position, die ohne Grund fehlt.
    /// </remarks>
    [Fact]
    public async Task Ein_Beginn_nach_dem_Ende_wird_abgewiesen()
    {
        var result = await Service().CreateAsync(CreateObjectType.Protection,
            new Dictionary<string, string?>
            {
                ["kind"] = nameof(PolicyKind.DisabilityInsurance),
                ["provider"] = "Musterkasse",
                ["premium"] = "42",
                ["interval"] = nameof(PremiumInterval.Monthly),
                ["startsOn"] = "2026-06-10",
                ["endsOn"] = "2024-03-02",
            });

        Assert.False(result.Ok);

        using var check = database.Context();
        Assert.Empty(check.Policies);
    }

    /// <summary>
    /// Der Beginn lässt sich an einem bestehenden Vertrag nachtragen.
    /// </summary>
    /// <remarks>
    /// <para><b>Der Weg, der zählt.</b> Die Prüfungen darüber messen das Anlegen — die zwölf
    /// Verträge in der echten Ablage bestehen aber längst, und nachzutragen ist genau das, was
    /// jemand mit ihnen tun will. Eine Eichung am 09.12.2026 zeigte, dass sie diesen Weg nicht
    /// berührten: Wer das Zuweisen im Bearbeiten herausnahm, bekam trotzdem Grün.</para>
    /// <para>Mit der Maske und nicht mit einem zusammengesetzten Wörterbuch, weil nur so auch
    /// die Vorbelegung mitgemessen wird: Käme der Beginn beim Aufschlagen nicht in die Maske
    /// zurück, löschte ihn jedes Speichern, das ihn nicht anrührt.</para>
    /// </remarks>
    [Fact]
    public async Task Der_Beginn_laesst_sich_an_einem_bestehenden_Vertrag_nachtragen()
    {
        var angelegt = await Service().CreateAsync(CreateObjectType.Protection,
            new Dictionary<string, string?>
            {
                ["kind"] = nameof(PolicyKind.DisabilityInsurance),
                ["provider"] = "Musterkasse",
                ["premium"] = "42",
                ["interval"] = nameof(PremiumInterval.Monthly),
            });

        Assert.True(angelegt.Ok, angelegt.Message);

        var id = angelegt.Id!.Value;

        using (var vorher = database.Context())
        {
            Assert.Null(vorher.Policies.Single(p => p.Id == id).StartsOn);
        }

        var maske = await Service().GetFormAsync(CreateObjectType.Protection, id);
        var werte = new Dictionary<string, string?>(maske!.Values!) { ["startsOn"] = "2019-03-14" };

        Assert.True((await Service().UpdateAsync(CreateObjectType.Protection, id, werte)).Ok);

        using (var nachher = database.Context())
        {
            Assert.Equal(
                new DateOnly(2019, 3, 14),
                nachher.Policies.Single(p => p.Id == id).StartsOn);
        }

        // Und ein Speichern, das den Beginn nicht anrührt, behält ihn.
        var zweite = await Service().GetFormAsync(CreateObjectType.Protection, id);
        Assert.True((await Service().UpdateAsync(
            CreateObjectType.Protection, id, zweite!.Values)).Ok);

        using var zuletzt = database.Context();
        Assert.Equal(
            new DateOnly(2019, 3, 14),
            zuletzt.Policies.Single(p => p.Id == id).StartsOn);
    }

    [Fact]
    public async Task Eine_Absicherung_bekommt_keinen_Wert_auch_nicht_versehentlich()
    {
        await Service().CreateAsync(CreateObjectType.Protection, new Dictionary<string, string?>
        {
            ["kind"] = nameof(PolicyKind.TermLife),
            ["provider"] = "Musterleben",
            ["premium"] = "42",
            ["interval"] = nameof(PremiumInterval.Monthly),

            // Diese beiden Felder gibt es im Absicherungs-Formular gar nicht.
            ["value"] = "250000",
            ["asOf"] = "2025-12-31",
        });

        using var check = database.Context();
        var policy = Assert.Single(check.Policies);
        Assert.False(policy.IsCapitalForming);
        Assert.Null(policy.AssetValue);
        Assert.Null(policy.CurrentValue);
    }

    [Fact]
    public async Task Betrag_wird_deutsch_und_englisch_gelesen()
    {
        foreach (var (input, expected) in new[] { ("1.234,56", 1234.56m), ("1234,56", 1234.56m), ("1234.56", 1234.56m) })
        {
            using var fresh = new TestDatabase();
            var service = Service(fresh);

            var result = await service.CreateAsync(CreateObjectType.Account, new Dictionary<string, string?>
            {
                ["kind"] = "checking",
                ["bank"] = "Testbank",
                ["opening"] = input,
                ["asOf"] = "2026-08-01",
            });

            Assert.True(result.Ok, input);
            using var check = fresh.Context();
            Assert.Equal(expected, check.Accounts.Single().OpeningBalance);
        }
    }

    [Fact]
    public async Task Jeder_Objekttyp_hat_ein_Formular_mit_Pflichtfeldern()
    {
        CreateObjectType[] types =
        [
            CreateObjectType.Account, CreateObjectType.Depot, CreateObjectType.Pension,
            CreateObjectType.Protection, CreateObjectType.Property, CreateObjectType.Contract,
            CreateObjectType.Budget, CreateObjectType.Vehicle,
        ];

        foreach (var type in types)
        {
            var form = await Service().GetFormAsync(type);

            Assert.NotNull(form);
            Assert.NotEmpty(form.Fields);
            Assert.Contains(form.Fields, f => f.Required);
            Assert.False(string.IsNullOrWhiteSpace(form.SubmitLabel), type.ToString());
        }
    }

    // ── Der Mandant ────────────────────────────────────────────────────────────────────────

    /// <summary>Eine schreibberechtigte Person in einem Haushalt.</summary>
    private static User Person(int haushalt, string name) => new()
    {
        HouseholdId = haushalt,
        Name = name,
        Email = $"{name.Replace(' ', '.').ToLowerInvariant()}@beispiel.test",
        PasswordHash = "nicht-geprueft",
        Role = HouseholdRole.Member,
    };

    /// <summary>
    /// Die Beteiligten eines Objekts kommen nur aus dem eigenen Haushalt.
    /// </summary>
    /// <remarks>
    /// <para>Benutzer tragen keinen Mandantenfilter: Sie werden gebraucht, bevor ein Haushalt
    /// feststeht, und ihre Abfragen müssen die Bedingung selbst mitbringen. Diese hier tat es
    /// nicht — das Immobilienformular führte die Namen fremder Haushalte auf.</para>
    /// <para>Die Anteilsfelder heißen nach der Benutzerkennung. Es war also nicht nur eine
    /// Namensanzeige: Ein Eigentumsanteil wäre auf eine Person außerhalb des Haushalts buchbar
    /// gewesen.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Beteiligten_kommen_nur_aus_dem_eigenen_Haushalt()
    {
        // Zweimal anlegen: Der erste Haushalt bekommt Id 1 — dieselbe, auf die der
        // Testkontext ohnehin sieht. Ohne den zweiten säße die „fremde“ Person im eigenen
        // Haushalt, und der Test wäre grün, ohne etwas zu prüfen.
        database.AddHousehold("Eigener Haushalt");
        var fremder = database.AddHousehold("Fremder Haushalt");

        Assert.NotEqual(database.HouseholdId, fremder);

        using (var context = database.Context())
        {
            context.Users.Add(Person(database.HouseholdId, "Eigen Eins"));
            context.Users.Add(Person(database.HouseholdId, "Eigen Zwei"));
            context.Users.Add(Person(fremder, "Fremde Person"));
            context.SaveChanges();
        }

        var form = await Service().GetFormAsync(CreateObjectType.Property);

        Assert.NotNull(form);
        Assert.Contains(form.Fields, f => f.Label.Contains("Eigen Eins", StringComparison.Ordinal));
        Assert.DoesNotContain(
            form.Fields, f => f.Label.Contains("Fremde Person", StringComparison.Ordinal));
    }

    // ── Was angelegt wurde ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// Das Ergebnis sagt, was entstanden ist: Zielart und Name.
    /// </summary>
    /// <remarks>
    /// Für den Prüfplatz, der gleich einen Beleg daran hängt. Ohne diese Angabe müsste er aus
    /// dem Objekttyp auf die Zielart schließen und den Namen aus den eingetippten Feldern
    /// zusammensuchen — zwei Annahmen über etwas, das der Server gerade geschrieben hat.
    /// </remarks>
    [Fact]
    public async Task Das_Ergebnis_nennt_Zielart_und_Namen()
    {
        var ergebnis = await Service().CreateAsync(CreateObjectType.Protection,
            new Dictionary<string, string?>
            {
                ["kind"] = nameof(PolicyKind.HouseholdContents),
                ["provider"] = "Musterkasse",
                ["premium"] = "156",
            });

        Assert.True(ergebnis.Ok);
        Assert.Equal(LinkTargetType.Policy, ergebnis.LinkTarget);
        Assert.False(string.IsNullOrWhiteSpace(ergebnis.Label));
    }

    /// <summary>
    /// Ein Budget bekommt keine Zielart — daran hängt kein Beleg.
    /// </summary>
    /// <remarks>
    /// Eine erfundene Zielart wäre schlimmer als keine: Der Prüfplatz böte das Budget zum
    /// Anhängen an, und die Verknüpfung liefe beim Speichern ins Leere.
    /// </remarks>
    [Fact]
    public async Task Ein_Budget_ist_kein_Verknuepfungsziel()
    {
        int kategorieId;
        using (var context = database.Context())
        {
            var kategorie = new Category { Name = "Haushalt", Direction = CategoryDirection.Expense };
            context.Categories.Add(kategorie);
            context.SaveChanges();
            kategorieId = kategorie.Id;
        }

        var ergebnis = await Service().CreateAsync(CreateObjectType.Budget,
            new Dictionary<string, string?>
            {
                ["category"] = kategorieId.ToString(),
                ["amount"] = "400",
            });

        Assert.True(ergebnis.Ok);
        Assert.Null(ergebnis.LinkTarget);
    }

    [Fact]
    public async Task Fahrzeug_verknuepft_die_Versicherung_statt_sie_zu_kopieren()
    {
        int policyId;
        using (var context = database.Context())
        {
            var policy = new Policy
            {
                Kind = PolicyKind.Vehicle,
                IsCapitalForming = false,
                Name = "Kfz MGV",
                Provider = "MGV",
                Premium = 494m,
                PremiumInterval = PremiumInterval.Yearly,
            };
            context.Policies.Add(policy);
            context.SaveChanges();
            policyId = policy.Id;
        }

        // Zur Auswahl steht nur, was ein Kfz-Vertrag ist — eine Hausratversicherung gehört
        // nicht ans Auto.
        var form = await Service().GetFormAsync(CreateObjectType.Vehicle);
        var field = form!.Fields.Single(f => f.Key == "policy");
        Assert.Contains(field.Options!, o => o.Value == policyId.ToString());

        var result = await Service().CreateAsync(CreateObjectType.Vehicle, new Dictionary<string, string?>
        {
            ["name"] = "Opel Astra Sports Tourer",
            ["plate"] = "HD-OA 17",
            ["policy"] = policyId.ToString(),
        });

        Assert.True(result.Ok);

        using var check = database.Context();
        var vehicle = Assert.Single(check.Vehicles);
        Assert.Equal(policyId, vehicle.PolicyId);

        // Der Vertrag bleibt genau einer — er wurde verwiesen, nicht kopiert.
        Assert.Single(check.Policies);
    }

    [Fact]
    public async Task Zweites_Fahrzeug_mit_demselben_Kennzeichen_wird_abgelehnt()
    {
        var values = new Dictionary<string, string?>
        {
            ["name"] = "Opel Astra Sports Tourer",
            ["plate"] = "HD-OA 17",
        };

        Assert.True((await Service().CreateAsync(CreateObjectType.Vehicle, values)).Ok);

        var second = await Service().CreateAsync(CreateObjectType.Vehicle, values);

        Assert.False(second.Ok);
        Assert.Equal("plate", second.FieldKey);
    }

    [Fact]
    public async Task Ohne_Analyse_wird_die_Datei_trotzdem_abgelegt()
    {
        // Der Handoff: lauffähig auch wenn die Analyse fehlt — dann dieselbe Maske, leer.
        using var content = new MemoryStream("nur ein Beleg"u8.ToArray());

        var result = await Service().AnalyseAsync(CreateObjectType.Pension, content, "Police.pdf");

        Assert.False(result.HasContent);
        Assert.Empty(result.Fields);
        Assert.Equal("Police.pdf", result.FileName);
        Assert.False(string.IsNullOrWhiteSpace(result.RelativePath));
        Assert.Contains("keine Analyse", result.Note);

        // Das Dokument existiert, die Herkunftstabelle bleibt leer — es wurde ja nichts gelesen.
        using var check = database.Context();
        Assert.Single(check.Documents);
        Assert.Empty(check.DocumentExtractions);
    }

    [Fact]
    public async Task Der_Dateiname_liefert_keine_Metadaten()
    {
        // Metadaten kommen aus dem Inhalt, nie aus dem Namen — auch wenn der noch so sprechend ist.
        using var content = new MemoryStream("x"u8.ToArray());

        var result = await Service().AnalyseAsync(
            CreateObjectType.Protection, content, "Hausrat_Nordstern_132EUR_2027-12-31.pdf");

        Assert.Empty(result.Fields);
    }

    [Fact]
    public async Task Bestätigen_ohne_gelesene_Werte_vermerkt_nichts()
    {
        using var content = new MemoryStream("x"u8.ToArray());
        await Service().AnalyseAsync(CreateObjectType.Pension, content, "Police.pdf");

        using var check = database.Context();
        var documentId = check.Documents.Single().Id;

        Assert.Equal(0, await Service().ConfirmExtractionsAsync(documentId));
    }

    // ── Mehrere Verträge bei einem Anbieter ───────────────────────────────────────────────

    /// <summary>
    /// Zwei Versicherungen derselben Art bei demselben Anbieter lassen sich anlegen.
    /// </summary>
    /// <remarks>
    /// Der Normalfall: zwei Autos, zwei Wohnungen, zwei Lebensversicherungen bei derselben
    /// Gesellschaft. Vorher prüfte die Anwendung die <em>Bezeichnung</em> — und die ist beim
    /// Anlegen abgeleitet, bei einer Absicherung die Vertragsart. Die zweite Hausratpolice wurde
    /// deshalb abgewiesen, obwohl es ein anderer Vertrag ist.
    /// </remarks>
    [Fact]
    public async Task Zwei_Versicherungen_bei_einem_Anbieter_sind_erlaubt()
    {
        Dictionary<string, string?> Police(string nummer) => new()
        {
            ["kind"] = nameof(PolicyKind.HouseholdContents),
            ["provider"] = "Nordstern Versicherung",
            ["number"] = nummer,
            ["premium"] = "156",
        };

        Assert.True((await Service().CreateAsync(CreateObjectType.Protection, Police("HR-1"))).Ok);

        var zweite = await Service().CreateAsync(CreateObjectType.Protection, Police("HR-2"));

        Assert.True(zweite.Ok);

        using var context = database.Context();
        Assert.Equal(2, context.Policies.Count(p => p.Provider == "Nordstern Versicherung"));
    }

    /// <summary>Auch zwei Vorsorgeverträge bei einer Gesellschaft gehen.</summary>
    /// <remarks>
    /// Dort ist die abgeleitete Bezeichnung der Anbieter selbst — sie kollidierte damit schon beim
    /// zweiten Vertrag desselben Hauses.
    /// </remarks>
    [Fact]
    public async Task Zwei_Vorsorgevertraege_bei_einer_Gesellschaft_sind_erlaubt()
    {
        Dictionary<string, string?> Vertrag(string nummer) => new()
        {
            ["kind"] = nameof(PolicyKind.CapitalLife),
            ["provider"] = "Musterleben",
            ["number"] = nummer,
            ["premium"] = "212",
            ["value"] = "10.000",
            ["asOf"] = "2026-06-30",
        };

        Assert.True((await Service().CreateAsync(CreateObjectType.Pension, Vertrag("LV-1"))).Ok);
        Assert.True((await Service().CreateAsync(CreateObjectType.Pension, Vertrag("LV-2"))).Ok);

        using var context = database.Context();
        Assert.Equal(2, context.Policies.Count(p => p.Provider == "Musterleben"));
    }

    /// <summary>
    /// Dieselbe Nummer beim selben Anbieter ist eine Doppelung und wird abgewiesen.
    /// </summary>
    /// <remarks>
    /// Sie identifiziert den Vertrag. Die Meldung nennt das Nummernfeld, nicht den Anbieter —
    /// dort liegt die Ursache.
    /// </remarks>
    [Fact]
    public async Task Dieselbe_Versicherungsnummer_wird_abgewiesen()
    {
        Dictionary<string, string?> Police() => new()
        {
            ["kind"] = nameof(PolicyKind.Vehicle),
            ["provider"] = "Musterschutz",
            ["number"] = "KFZ-4711",
            ["premium"] = "78,40",
        };

        Assert.True((await Service().CreateAsync(CreateObjectType.Protection, Police())).Ok);

        var zweite = await Service().CreateAsync(CreateObjectType.Protection, Police());

        Assert.False(zweite.Ok);
        Assert.Equal("number", zweite.FieldKey);
        Assert.Contains("KFZ-4711", zweite.Message);
    }

    /// <summary>
    /// Ohne Nummer wird nichts abgewiesen.
    /// </summary>
    /// <remarks>
    /// Dann trägt der Bestand keine Angabe, an der sich eine Doppelung erkennen ließe — und ein
    /// Verdacht ist kein Grund, den zweiten Vertrag zu verweigern.
    /// </remarks>
    [Fact]
    public async Task Ohne_Nummer_wird_nichts_abgewiesen()
    {
        Dictionary<string, string?> Police() => new()
        {
            ["kind"] = nameof(PolicyKind.Liability),
            ["provider"] = "Zahlwerk Direkt",
            ["premium"] = "89",
        };

        Assert.True((await Service().CreateAsync(CreateObjectType.Protection, Police())).Ok);
        Assert.True((await Service().CreateAsync(CreateObjectType.Protection, Police())).Ok);

        using var context = database.Context();
        Assert.Equal(2, context.Policies.Count());
    }

    /// <summary>Auch beim Bearbeiten führt dieselbe Nummer nicht zu zwei gleichen Verträgen.</summary>
    [Fact]
    public async Task Beim_Bearbeiten_wird_dieselbe_Nummer_abgewiesen()
    {
        Dictionary<string, string?> Police(string nummer) => new()
        {
            ["kind"] = nameof(PolicyKind.HouseholdContents),
            ["provider"] = "Nordstern Versicherung",
            ["number"] = nummer,
            ["premium"] = "156",
        };

        var erste = await Service().CreateAsync(CreateObjectType.Protection, Police("HR-1"));
        var zweite = await Service().CreateAsync(CreateObjectType.Protection, Police("HR-2"));

        Assert.True(erste.Ok);
        Assert.True(zweite.Ok);

        var id = zweite.Id!.Value;

        var maske = await Service().GetFormAsync(CreateObjectType.Protection, id);
        var werte = new Dictionary<string, string?>(maske!.Values!) { ["number"] = "HR-1" };

        var ergebnis = await Service().UpdateAsync(CreateObjectType.Protection, id, werte);

        Assert.False(ergebnis.Ok);
        Assert.Equal("number", ergebnis.FieldKey);

        // Und der eigene Vertrag darf seine eigene Nummer behalten.
        Assert.True((await Service().UpdateAsync(
            CreateObjectType.Protection, id, maske.Values)).Ok);
    }

    // ── Vorbelegung von Zahlenfeldern ─────────────────────────────────────────────────────

    /// <summary>
    /// Eine Zahl mit Nachkommastelle kommt mit Punkt zurück in die Maske.
    /// </summary>
    /// <remarks>
    /// <para>Zahlenfelder rendern als <c>&lt;input type="number"&gt;</c>, und ein solches Feld
    /// verwirft „38,5“ als ungültig: es steht dann <em>leer</em> da, und das nächste Speichern
    /// löscht die gepflegte Angabe. Betroffen waren Arbeitszeit, Entfernung zur Arbeit,
    /// Eigentumsanteil und Wohnfläche.</para>
    /// <para>Derselbe Fehler wie bei den Wertbestandteilen einer Police (Handoff 20, §19.4):
    /// eine Vorbelegung, die das Feld nicht annimmt, ist ein stiller Datenverlust.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Zahlenfeld_wird_mit_Punkt_vorbelegt()
    {
        int objekt;

        using (var context = database.Context())
        {
            var haus = new Property
            {
                Name = "Haus mit halben Metern",
                PurchaseDate = new DateOnly(2019, 4, 1),
                MarketValue = 400000m,
                LivingArea = 150.5m,
            };

            context.Properties.Add(haus);
            context.SaveChanges();
            objekt = haus.Id;
        }

        var maske = await Service().GetFormAsync(CreateObjectType.Property, objekt);

        Assert.Equal("150.5", maske!.Values!["area"]);

        // Und zurückgeschickt landet derselbe Wert wieder im Bestand — nicht 1505 und nicht null.
        var ergebnis = await Service().UpdateAsync(
            CreateObjectType.Property, objekt, maske.Values);

        Assert.True(ergebnis.Ok);

        using var pruefung = database.Context();
        Assert.Equal(150.5m, pruefung.Properties.Single(p => p.Id == objekt).LivingArea);
    }

    /// <summary>Ganze Zahlen bleiben ohne Nachkomma-Anhang.</summary>
    /// <remarks>
    /// „142“ und nicht „142.00“: das Feld soll aussehen wie eingegeben, sonst liest es sich wie
    /// eine Genauigkeit, die niemand gemeint hat.
    /// </remarks>
    [Fact]
    public async Task Eine_ganze_Zahl_bleibt_ganz()
    {
        int objekt;

        using (var context = database.Context())
        {
            var haus = new Property
            {
                Name = "Haus mit ganzen Metern",
                PurchaseDate = new DateOnly(2019, 4, 1),
                MarketValue = 400000m,
                LivingArea = 142m,
            };

            context.Properties.Add(haus);
            context.SaveChanges();
            objekt = haus.Id;
        }

        var maske = await Service().GetFormAsync(CreateObjectType.Property, objekt);

        Assert.Equal("142", maske!.Values!["area"]);
    }

    // ── Objektbezogen ohne Objekt ──────────────────────────────────────────────────────────
    //
    // Der Fall, der einen Abfallvertrag verschwinden ließ: Das Häkchen „objektbezogen“ steht
    // vorbelegt an, die Immobilie ist freiwillig. Wer sie übersieht, legt einen Vertrag an,
    // dessen Kosten zu einem Objekt zählen sollen, das er nicht nennt — und findet ihn danach
    // bei keiner Immobilie, ohne dass irgendwo etwas fehlte.

    private int Immobilie(string name = "Haus Musterweg 3")
    {
        using var context = database.Context();
        var objekt = new Property { Name = name, Address = "Musterweg 3, 12345 Musterstadt" };
        context.Properties.Add(objekt);
        context.SaveChanges();
        return objekt.Id;
    }

    private static Dictionary<string, string?> Vertragswerte(
        string? property = null, string? objekt = null)
    {
        var werte = new Dictionary<string, string?>
        {
            ["name"] = "Abfall",
            ["provider"] = "Landkreis Musterkreis",
            ["amount"] = "38,90",
            ["rhythm"] = nameof(PremiumInterval.Quarterly),
        };

        if (property is not null)
        {
            werte["property"] = property;
        }

        if (objekt is not null)
        {
            werte["objekt"] = objekt;
        }

        return werte;
    }

    [Fact]
    public async Task Objektbezogen_ohne_Immobilie_wird_abgewiesen()
    {
        Immobilie();

        var ergebnis = await Service().CreateAsync(CreateObjectType.Contract, Vertragswerte());

        Assert.False(ergebnis.Ok);
        Assert.Equal("property", ergebnis.FieldKey);
        Assert.Contains("Lebenshaltung", ergebnis.Message);

        // Und nichts ist entstanden: Ein abgewiesenes Formular legt nichts an.
        using var check = database.Context();
        Assert.Empty(check.Contracts);
    }

    [Fact]
    public async Task Mit_gewaehlter_Immobilie_geht_es_durch()
    {
        var objekt = Immobilie();

        var ergebnis = await Service().CreateAsync(
            CreateObjectType.Contract, Vertragswerte(property: objekt.ToString()));

        Assert.True(ergebnis.Ok, ergebnis.Message);

        using var check = database.Context();
        var vertrag = Assert.Single(check.Contracts);
        Assert.Equal(objekt, vertrag.PropertyId);
        Assert.True(vertrag.PropertyRelated);
    }

    /// <summary>
    /// Wer „Lebenshaltung“ wählt, braucht keine Immobilie.
    /// </summary>
    /// <remarks>
    /// Der Mobilfunkvertrag ist der Fall: Er gehört zu keinem Objekt, und die Prüfung darf ihn
    /// nicht aufhalten.
    /// </remarks>
    [Fact]
    public async Task Ohne_Objektbezug_braucht_es_keine_Immobilie()
    {
        Immobilie();

        var ergebnis = await Service().CreateAsync(
            CreateObjectType.Contract, Vertragswerte(objekt: "nein"));

        Assert.True(ergebnis.Ok, ergebnis.Message);

        using var check = database.Context();
        Assert.False(Assert.Single(check.Contracts).PropertyRelated);
    }

    /// <summary>
    /// Ohne erfasste Immobilie wird gar nicht erst gefragt.
    /// </summary>
    /// <remarks>
    /// Die Auswahl wäre leer. Eine Pflicht, die sich nicht erfüllen lässt, sperrte das
    /// Formular für alle, die noch kein Objekt erfasst haben.
    /// </remarks>
    [Fact]
    public async Task Ohne_jede_Immobilie_haelt_die_Pruefung_nicht_auf()
    {
        var ergebnis = await Service().CreateAsync(CreateObjectType.Contract, Vertragswerte());

        Assert.True(ergebnis.Ok, ergebnis.Message);
    }

    /// <summary>Beim Bearbeiten gilt dasselbe — und der Vertrag bleibt unberührt.</summary>
    [Fact]
    public async Task Beim_Bearbeiten_bleibt_der_Vertrag_unveraendert_wenn_das_Objekt_fehlt()
    {
        var objekt = Immobilie();
        var angelegt = await Service().CreateAsync(
            CreateObjectType.Contract, Vertragswerte(property: objekt.ToString()));

        var ohneObjekt = Vertragswerte();
        ohneObjekt["amount"] = "99,99";

        var ergebnis = await Service().UpdateAsync(
            CreateObjectType.Contract, angelegt.Id!.Value, ohneObjekt);

        Assert.False(ergebnis.Ok);
        Assert.Equal("property", ergebnis.FieldKey);

        using var check = database.Context();
        var vertrag = Assert.Single(check.Contracts);
        Assert.Equal(objekt, vertrag.PropertyId);
        Assert.Equal(38.90m, vertrag.Amount);
    }

    // ── Bezeichnung und Bereich ────────────────────────────────────────────────────────────
    //
    // Der Vertrag kannte acht feste Arten und keinen Bereich. Eine Kontoführungsgebühr hieß
    // damit „Sonstiges“, lag unter „Wohnen“, und eine zweite Gebühr bei derselben Bank ließ
    // sich gar nicht erst anlegen.

    [Fact]
    public async Task Ein_Vertrag_traegt_die_Bezeichnung_die_man_ihm_gibt()
    {
        var werte = Vertragswerte(objekt: "nein");
        werte["name"] = "Kontoführung";
        werte["provider"] = "Musterbank";

        var ergebnis = await Service().CreateAsync(CreateObjectType.Contract, werte);

        Assert.True(ergebnis.Ok, ergebnis.Message);

        using var check = database.Context();
        Assert.Equal("Kontoführung", Assert.Single(check.Contracts).Name);
    }

    /// <summary>
    /// Zwei Gebühren bei derselben Bank gehen nebeneinander.
    /// </summary>
    /// <remarks>
    /// Die Doppelprüfung läuft über Bezeichnung und Anbieter. Solange beide „Sonstiges“ hießen,
    /// wies sie die zweite ab — und das war kein Schutz, sondern eine Folge der zu engen
    /// Auswahl.
    /// </remarks>
    [Fact]
    public async Task Zwei_verschiedene_Gebuehren_beim_selben_Anbieter_gehen()
    {
        var erste = Vertragswerte(objekt: "nein");
        erste["name"] = "Kontoführung";
        erste["provider"] = "Musterbank";

        var zweite = Vertragswerte(objekt: "nein");
        zweite["name"] = "Depotgebühr";
        zweite["provider"] = "Musterbank";

        Assert.True((await Service().CreateAsync(CreateObjectType.Contract, erste)).Ok);

        var ergebnis = await Service().CreateAsync(CreateObjectType.Contract, zweite);
        Assert.True(ergebnis.Ok, ergebnis.Message);

        using var check = database.Context();
        Assert.Equal(2, check.Contracts.Count());
    }

    /// <summary>Derselbe Vertrag beim selben Anbieter bleibt abgewiesen.</summary>
    [Fact]
    public async Task Derselbe_Vertrag_zweimal_bleibt_abgewiesen()
    {
        var werte = Vertragswerte(objekt: "nein");
        werte["name"] = "Kontoführung";
        werte["provider"] = "Musterbank";

        Assert.True((await Service().CreateAsync(CreateObjectType.Contract, werte)).Ok);

        var zweiter = await Service().CreateAsync(
            CreateObjectType.Contract, new Dictionary<string, string?>(werte));

        Assert.False(zweiter.Ok);
        Assert.Equal("provider", zweiter.FieldKey);
    }

    [Fact]
    public async Task Der_gewaehlte_Bereich_wird_gespeichert()
    {
        var werte = Vertragswerte(objekt: "nein");
        werte["name"] = "Kontoführung";
        werte["bereich"] = nameof(DocumentArea.Finance);

        Assert.True((await Service().CreateAsync(CreateObjectType.Contract, werte)).Ok);

        using var check = database.Context();
        Assert.Equal(DocumentArea.Finance, Assert.Single(check.Contracts).Area);
    }

    /// <summary>
    /// Ohne Angabe bleibt der Bereich stehen.
    /// </summary>
    /// <remarks>
    /// Dieselbe Vorsicht wie beim Zahlungstakt: Ein Formular, das das Feld nicht mitschickt,
    /// darf einen gepflegten Bereich nicht stillschweigend auf „Wohnen“ zurückstellen.
    /// </remarks>
    [Fact]
    public async Task Ohne_Angabe_bleibt_der_Bereich_wie_er_war()
    {
        var werte = Vertragswerte(objekt: "nein");
        werte["name"] = "Kontoführung";
        werte["bereich"] = nameof(DocumentArea.Finance);

        var angelegt = await Service().CreateAsync(CreateObjectType.Contract, werte);

        var ohneBereich = Vertragswerte(objekt: "nein");
        ohneBereich["name"] = "Kontoführung";
        ohneBereich["amount"] = "12,50";

        Assert.True((await Service().UpdateAsync(
            CreateObjectType.Contract, angelegt.Id!.Value, ohneBereich)).Ok);

        using var check = database.Context();
        var vertrag = Assert.Single(check.Contracts);
        Assert.Equal(DocumentArea.Finance, vertrag.Area);
        Assert.Equal(12.50m, vertrag.Amount);
    }

    /// <summary>Beim Bearbeiten kommt der Bereich vorbefüllt zurück.</summary>
    [Fact]
    public async Task Der_Bereich_steht_im_Bearbeiten_Formular()
    {
        var werte = Vertragswerte(objekt: "nein");
        werte["name"] = "Kontoführung";
        werte["bereich"] = nameof(DocumentArea.Finance);

        var angelegt = await Service().CreateAsync(CreateObjectType.Contract, werte);
        var maske = await Service().GetFormAsync(CreateObjectType.Contract, angelegt.Id);

        Assert.Equal(nameof(DocumentArea.Finance), maske!.Values!["bereich"]);
        Assert.Contains(maske.Fields, f => f.Key == "bereich");
    }

    // ── Aus einem Schreiben ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Aus einem Schreiben wird ein offener Posten — und der Beleg hängt danach an ihm.
    /// </summary>
    /// <remarks>
    /// <para>Der Weg, den ein Bescheid nimmt. Er verlangt Geld, und ein Vorgang aus einem Beleg
    /// kennt keines: Die Zahl steht in seiner Zeile als Text, und keine Buchung findet sie. Als
    /// offener Posten hat sie einen Betrag, eine Frist und eine Zahlungssuche.</para>
    /// <para><b>Die Verknüpfung macht der Server</b> und nicht die Oberfläche. Ein zweiter
    /// Aufruf von dort könnte scheitern, und zurück bliebe ein Posten, dem niemand ansieht, aus
    /// welchem Schreiben er stammt — während der Beleg weiter aussieht, als hinge er an nichts.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task Ein_offener_Posten_aus_einem_Beleg_haengt_danach_an_ihm()
    {
        var belegId = Bescheid();

        var formular = await Service().GetFormAsync(CreateObjectType.Invoice, null, belegId);
        var werte = Vorbelegt(formular!);

        // Was auf dem Blatt steht, muss niemand abtippen.
        Assert.Equal("Finanzamt Musterstadt", werte["payee"]);
        Assert.Equal("2026-11-02", werte["issued"]);
        Assert.Equal("2026-11-27", werte["due"]);
        Assert.Equal("4100,00", werte["amount"]);

        var ergebnis = await Service().CreateAsync(CreateObjectType.Invoice, werte, belegId);
        Assert.True(ergebnis.Ok);

        using var context = database.Context();

        var verknuepfung = Assert.Single(context.DocumentLinks.Where(l => l.DocumentId == belegId));
        Assert.Equal(LinkTargetType.Invoice, verknuepfung.TargetType);
        Assert.Equal(ergebnis.Id, verknuepfung.TargetId);

        var posten = context.Invoices.Single(i => i.Id == ergebnis.Id);
        Assert.Equal(4100.00m, posten.Amount);
        Assert.Equal(new DateOnly(2026, 11, 27), posten.DueOn);
        Assert.Equal(InvoiceStatus.Open, posten.Status);
    }

    /// <summary>Ohne Beleg bleibt es beim bloßen Anlegen.</summary>
    [Fact]
    public async Task Ein_Posten_ohne_Beleg_haengt_an_nichts()
    {
        Bescheid();

        var ergebnis = await Service().CreateAsync(CreateObjectType.Invoice, new Dictionary<string, string?>
        {
            ["subject"] = "Grunderwerbsteuer",
            ["amount"] = "4100,00",
            ["issued"] = "2026-11-02",
            ["due"] = "2026-11-27",
        });

        Assert.True(ergebnis.Ok);

        using var context = database.Context();
        Assert.Empty(context.DocumentLinks);
    }

    /// <summary>
    /// Ein Bescheid in der Ablage, mit seinem gelesenen Text.
    /// </summary>
    /// <remarks>
    /// Erfunden, in der Gestalt eines echten: dieselben Beschriftungen, dieselbe Macke der
    /// Texterkennung hinter dem zweiten Punkt — ausgedachter Ort, ausgedachte Zahlen.
    /// </remarks>
    private int Bescheid()
    {
        using var context = database.Context();

        var dokument = new Document
        {
            Title = "Steuerbescheid Musterstadt",
            RelativePath = $"Wohnen/{Guid.NewGuid():N}.pdf",
            FileName = "Steuerbescheid Musterstadt.pdf",
            Extension = ".pdf",
            Area = DocumentArea.Housing,
            DocumentDate = new DateOnly(2026, 11, 2),
            ContentText = """
                Finanzamt Musterstadt
                Bescheid über Grunderwerbsteuer
                Bescheid vom 02.11.2026
                Gesamtbetrag der Gegenleistung 164.000,00
                Bereits getilgt/ausgezahlt 0,00
                Noch zu zahlen 4.100,00
                Bitte zahlen Sie
                spätestens am 27.11. 2026 4.100,00
                """,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(dokument);
        context.SaveChanges();
        return dokument.Id;
    }

    /// <summary>Die Vorgabewerte eines Formulars als Eingabe — so wie die Maske sie übernimmt.</summary>
    private static Dictionary<string, string?> Vorbelegt(CreateFormDto formular)
        => formular.Fields
            .Where(f => f.DefaultValue is { Length: > 0 })
            .ToDictionary(f => f.Key, f => (string?)f.DefaultValue);

    public void Dispose()
    {
        database.Dispose();
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
