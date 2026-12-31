using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using FinanzApp.Shared.Formatting;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Der Steuerjahr-Bericht — v5-Handoff, Abschnitt 15.
/// </summary>
/// <remarks>
/// <para>Er sammelt Kandidaten mit Belegbezug und rechnet keine Steuer. Höchstbeträge,
/// zumutbare Belastung und die Trennung Arbeitslohn/Material hängen an Größen, die diese
/// Anwendung nicht kennt; sie zu unterschlagen wäre schlimmer, als sie wegzulassen.</para>
/// <para><b>Jede Position ist abgeleitet, keine ist gepflegt.</b> Es gibt keine
/// Steuerpositions-Tabelle: die Beiträge stehen in den Verträgen, die Eigenanteile in den
/// PKV-Vorgängen, die Handwerkerleistungen in den Buchungen. Der Grund steht in Abschnitt 15.4 —
/// vorher nannten PKV-Bilanz und Steuerbericht zwei verschiedene Zahlen für dieselbe Aussage,
/// weil eine davon abgetippt war.</para>
/// </remarks>
public sealed class TaxYearService(FinanzAppDbContext db, HealthBalanceService health, IClock clock)
{
    /// <summary>
    /// Kilometersatz der Entfernungspauschale für die ersten zwanzig Kilometer.
    /// </summary>
    /// <remarks>
    /// Ab dem einundzwanzigsten Kilometer gilt <see cref="LongDistanceRate"/>. Beide Sätze sind
    /// Gesetz und keine Schätzung; geschätzt ist allein, ob der Weg an so vielen Tagen wirklich
    /// gefahren wurde — deshalb trägt die Position trotzdem das Kennzeichen.
    /// </remarks>
    private const decimal ShortDistanceRate = 0.30m;

    private const decimal LongDistanceRate = 0.38m;

    private const int ShortDistanceLimit = 20;

    public async Task<TaxYearDto> GetAsync(int? year = null, CancellationToken ct = default)
    {
        var jahre = await YearsAsync(ct);

        // Ohne Angabe das laufende Jahr. Es steht immer in der Liste, auch wenn es noch leer
        // ist — wer den Bericht im Januar öffnet, will nicht im Vorjahr landen.
        var jahr = year ?? clock.Today.Year;

        var positionen = new List<TaxPositionDto>();
        positionen.AddRange(await PensionsAsync(jahr, ct));
        positionen.AddRange(await HealthAsync(jahr, ct));
        positionen.AddRange(await BookingsAsync(jahr, TaxCategory.Handwerkerleistung, TaxSectionKind.Handwerker, ct));
        positionen.AddRange(await CommuteAsync(jahr, ct));
        positionen.AddRange(await BookingsAsync(jahr, TaxCategory.Werbungskosten, TaxSectionKind.Werbungskosten, ct));

        // Eine Position über 0 € ist keine Steuerposition: sie steht unten und zählt nirgends mit.
        var gezaehlt = positionen.Where(p => !p.Pending).ToList();

        return new TaxYearDto
        {
            Year = jahr,
            Years = jahre,

            // Nur Abschnitte, die etwas enthalten. Ein leerer Abschnitt mit Einschränkungstext
            // behauptete eine Prüfung, die niemand angestellt hat.
            Sections =
            [
                .. Captions
                    .Where(c => gezaehlt.Any(p => p.Section == c.Key))
                    .Select(c => new TaxSectionDto
                    {
                        Kind = c.Key,
                        Title = c.Value.Title,
                        Caveat = c.Value.Caveat,
                        Positions = [.. gezaehlt.Where(p => p.Section == c.Key).OrderByDescending(p => p.Amount)],
                    }),
            ],

            Pending = [.. positionen.Where(p => p.Pending)],
            Excluded = Exclusions,
            File = await FileAsync(jahr, ct),
        };
    }

    // ── Die Akte ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Was mit diesem Jahr geschah — oder der leere Vorschlag, wenn noch nichts geschah.
    /// </summary>
    /// <remarks>
    /// Es wird nichts angelegt. Ein Jahr ohne Akte ist offen, und eine Zeile für jedes Jahr
    /// anzulegen, das jemand nur aufgeschlagen hat, behauptete eine Beschäftigung, die nie
    /// stattfand. <c>Exists</c> sagt, welcher Fall vorliegt.
    /// </remarks>
    private async Task<TaxYearFileDto> FileAsync(int jahr, CancellationToken ct)
    {
        var akte = await db.TaxYears.AsNoTracking()
            .FirstOrDefaultAsync(j => j.Year == jahr, ct);

        return akte is null
            ? new TaxYearFileDto { Year = jahr, Status = TaxYearStatus.Open, Exists = false }
            : new TaxYearFileDto
            {
                Year = akte.Year,
                Status = akte.Status,
                FiledOn = akte.FiledOn,
                AssessedOn = akte.AssessedOn,
                Result = akte.Result,
                Note = akte.Note,
                Exists = true,
            };
    }

    /// <summary>
    /// Trägt ein, was mit dem Jahr geschah.
    /// </summary>
    /// <remarks>
    /// <para>Die Akte entsteht beim ersten Speichern. Danach wird sie geändert — der eindeutige
    /// Index auf Haushalt und Jahr lässt keine zweite zu, und das ist gewollt: Zwei Akten zu
    /// einem Jahr wären zwei Antworten auf dieselbe Frage.</para>
    /// <para><b>Was nicht zum Stand passt, wird abgewiesen</b> und nicht stillschweigend
    /// gelöscht. Ein Bescheiddatum an einem offenen Jahr ist ein Vertipper des Nutzers, keine
    /// Anweisung an die Anwendung — und ein weggeworfenes Datum fällt niemandem auf.</para>
    /// </remarks>
    public async Task<TaxYearFileDto> SaveFileAsync(
        int jahr, SaveTaxYearRequest request, CancellationToken ct = default)
    {
        if (jahr < 1990 || jahr > clock.Today.Year + 1)
        {
            throw new ArgumentException(
                "Für dieses Jahr gibt es keine Steuerakte - es liegt zu weit zurück oder voraus.");
        }

        if (request.Status == TaxYearStatus.Open
            && (request.FiledOn is not null || request.AssessedOn is not null
                || request.Result is not null))
        {
            throw new ArgumentException(
                "Ein offenes Jahr trägt weder Abgabe noch Bescheid. Setze den Stand voraus "
                + "oder nimm die Daten heraus.");
        }

        if (request.Status == TaxYearStatus.Filed
            && (request.AssessedOn is not null || request.Result is not null))
        {
            throw new ArgumentException(
                "Solange nur eingereicht ist, steht das Ergebnis noch nicht fest - "
                + "Bescheiddatum und Betrag gehören zum Stand 'beschieden'.");
        }

        if (request.FiledOn is { } ab && request.AssessedOn is { } be && be < ab)
        {
            throw new ArgumentException("Der Bescheid kann nicht vor der Abgabe liegen.");
        }

        var akte = await db.TaxYears.FirstOrDefaultAsync(j => j.Year == jahr, ct);

        if (akte is null)
        {
            akte = new TaxYear { Year = jahr, CreatedAt = clock.Now };
            db.TaxYears.Add(akte);
        }

        akte.Status = request.Status;
        akte.FiledOn = request.FiledOn;
        akte.AssessedOn = request.AssessedOn;
        akte.Result = request.Result;
        akte.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        akte.UpdatedAt = clock.Now;

        await db.SaveChangesAsync(ct);

        return await FileAsync(jahr, ct);
    }

    // ── Die Checkliste ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Macht aus einer fehlenden Unterlage einen Vorgang.
    /// </summary>
    /// <remarks>
    /// <para>Auf Knopfdruck und nicht von selbst. Sieben fehlende Belege ergäben sieben
    /// Vorgänge auf einen Schlag, und im Januar jedes Jahres wieder - eine Vorgangsliste voll
    /// mit etwas, das niemand angefordert hat, liest irgendwann keiner mehr.</para>
    /// <para><b>Die Position hat keine Zeile und darum keine Kennung.</b> Sie ist abgeleitet
    /// und kann zwischen zwei Aufrufen verschwinden. Wiedererkannt wird sie am Titel; wer
    /// zweimal auf denselben Knopf tippt, bekommt denselben Vorgang zurück.</para>
    /// <para>Geprüft wird am gerechneten Bericht und nicht am Zuruf. Sonst liesse sich ein
    /// Vorgang zu einer Position anlegen, die es nie gab, und er stimmte mit nichts überein.</para>
    /// </remarks>
    public async Task<TaskItemDto?> AddDocumentTaskAsync(
        SaveTaxDocumentTaskRequest request, TaskService vorgaenge, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Label))
        {
            throw new ArgumentException("Ohne Bezeichnung lässt sich kein Vorgang anlegen.");
        }

        var bericht = await GetAsync(request.Year, ct);

        var position = bericht.Missing.FirstOrDefault(
            p => p.Section == request.Section && p.Label == request.Label);

        if (position is null)
        {
            return null;
        }

        var titel = $"Beleg anfordern: {position.Label}";

        var vorhanden = await db.TaskItems
            .FirstOrDefaultAsync(v => v.Title == titel && v.State != TaskState.Done, ct);

        if (vorhanden is not null)
        {
            return await vorgaenge.GetAsync(vorhanden.Id, ct);
        }

        return await vorgaenge.CreateAsync(
            new CreateTaskRequest
            {
                Title = titel,
                Detail = $"{position.Evidence} · Steuerjahr {request.Year}",
            },
            ct);
    }

    // ── Abschnitte ─────────────────────────────────────────────────────────────────────────

    /// <summary>Titel und Einschränkung je Abschnitt.</summary>
    /// <remarks>
    /// Die Einschränkung steht im Bericht neben der Summe und nicht als Fußnote. „Nur
    /// Arbeitslohn, nicht Material“ entscheidet darüber, ob die Zahl darüber überhaupt etwas
    /// wert ist — wer sie überliest, reicht eine falsche Summe ein.
    /// </remarks>
    private static readonly Dictionary<TaxSectionKind, (string Title, string Caveat)> Captions = new()
    {
        [TaxSectionKind.Vorsorge] = (
            "Vorsorgeaufwendungen",
            "Kranken-, BU- und Rentenbeiträge. Für Riester braucht das Finanzamt die "
            + "Bescheinigung des Anbieters, nicht die Buchung."),

        [TaxSectionKind.Krankheit] = (
            "Krankheitskosten",
            "Nur Eigenanteile — erstattete Beträge zählen nicht. Wirksam erst über der "
            + "zumutbaren Belastung; die App kennt dein zu versteuerndes Einkommen nicht und "
            + "rechnet sie deshalb nicht aus."),

        [TaxSectionKind.Handwerker] = (
            "Handwerkerleistungen",
            "Nur Arbeitslohn, nicht Material — die App trennt das nicht selbst. Barzahlung wird "
            + "nicht anerkannt; alle Positionen hier stammen aus Kontobuchungen."),

        [TaxSectionKind.Werbungskosten] = (
            "Werbungskosten",
            "Kandidaten, keine Feststellung. Die Entfernungspauschale ist aus Entfernung und "
            + "Arbeitstagen gerechnet und muss geprüft werden."),
    };

    /// <summary>
    /// Was bewusst fehlt, mit Grund.
    /// </summary>
    /// <remarks>
    /// Der Block ist so wichtig wie die Summen: ohne ihn hält der Leser die Liste für
    /// vollständig. Die vier Fälle sind die, die in einem Haushalt mit Immobilie, Fahrzeug und
    /// privater Krankenversicherung regelmäßig für die Rückfrage sorgen.
    /// </remarks>
    private static readonly IReadOnlyList<TaxExclusionDto> Exclusions =
    [
        new("Darlehenszinsen der selbst genutzten Immobilie", "selbst genutzt — nicht absetzbar"),
        new("Kfz-Versicherung", "privat genutzt"),
        new("Beiträge zur Kapitallebensversicherung", "Altvertrag ohne Abzug"),
        new("Erstattete Arztrechnungen", "kein Eigenanteil"),
    ];

    // ── Vorsorgeaufwendungen ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Beiträge zu Kranken-, BU-, Risikoleben- und Altersvorsorgeverträgen.
    /// </summary>
    /// <remarks>
    /// Anteilig auf das Jahr: ein Vertrag, der im Juli beginnt, kostet in diesem Jahr sechs
    /// Monate. Den vollen Jahresbeitrag anzusetzen wäre bequem und falsch.
    /// </remarks>
    private async Task<List<TaxPositionDto>> PensionsAsync(int jahr, CancellationToken ct)
    {
        var vertraege = await db.Policies.AsNoTracking()
            .Where(p => Deductible.Contains(p.Kind))
            .ToListAsync(ct);

        var belegt = await LinkedAsync(LinkTargetType.Policy, ct);
        var positionen = new List<TaxPositionDto>();

        foreach (var vertrag in vertraege)
        {
            var monate = MonthsIn(jahr, vertrag.StartsOn, vertrag.EndsOn);
            if (monate == 0)
            {
                continue;
            }

            var betrag = decimal.Round(Yearly(vertrag) * monate / 12m, 2);
            if (betrag <= 0m)
            {
                continue;
            }

            // Riester ist der Sonderfall aus dem Handoff: die Buchung genügt dem Finanzamt
            // nicht, es will die Bescheinigung des Anbieters. Der Beleg heißt deshalb anders.
            var braucht = vertrag.Kind == PolicyKind.Riester;
            var vorhanden = !braucht && belegt.Contains(vertrag.Id);

            positionen.Add(new TaxPositionDto
            {
                Section = TaxSectionKind.Vorsorge,
                Label = vertrag.Name + " · Beiträge",
                Amount = betrag,
                Evidence = braucht
                    ? "Anbieterbescheinigung"
                    : vorhanden ? "Beitragsnachweis am Vertrag" : $"Beitragsrechnung {jahr}",
                DocumentMissing = !vorhanden,
                Href = $"/police/{vertrag.Id}",
            });
        }

        return positionen;
    }

    /// <summary>Vertragsarten, deren Beiträge überhaupt in Frage kommen.</summary>
    private static readonly PolicyKind[] Deductible =
    [
        PolicyKind.Health,
        PolicyKind.DisabilityInsurance,
        PolicyKind.TermLife,
        PolicyKind.Riester,
        PolicyKind.Pension,
        PolicyKind.OccupationalPension,
    ];

    private static decimal Yearly(Policy p) => p.PremiumInterval switch
    {
        PremiumInterval.Monthly => p.Premium * 12m,
        PremiumInterval.Quarterly => p.Premium * 4m,
        PremiumInterval.HalfYearly => p.Premium * 2m,
        _ => p.Premium,
    };

    /// <summary>Wie viele Monate eines Jahres ein Zeitraum abdeckt.</summary>
    private static int MonthsIn(int jahr, DateOnly? von, DateOnly? bis)
    {
        var start = new DateOnly(jahr, 1, 1);
        var ende = new DateOnly(jahr, 12, 31);

        if (von is { } a && a > ende)
        {
            return 0;
        }

        if (bis is { } b && b < start)
        {
            return 0;
        }

        var ersterMonat = von is { } s && s > start ? s.Month : 1;
        var letzterMonat = bis is { } e && e < ende ? e.Month : 12;

        return Math.Max(0, letzterMonat - ersterMonat + 1);
    }

    // ── Krankheitskosten ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Eigenanteile — aus derselben Rechnung wie die PKV-Bilanz.
    /// </summary>
    /// <remarks>
    /// Nicht nachgebaut, sondern <see cref="HealthBalanceService"/> gefragt. Genau daran ist der
    /// Prototyp gescheitert: 9.620 € in der Bilanz gegen 12.798 € im Bericht für dieselbe
    /// Aussage, weil die Apotheke einmal doppelt zählte. Zwei Rechnungen für eine Größe laufen
    /// irgendwann auseinander, und der Tag, an dem es passiert, fällt niemandem auf.
    /// </remarks>
    private async Task<List<TaxPositionDto>> HealthAsync(int jahr, CancellationToken ct)
    {
        var bilanz = await health.GetAsync(jahr, allYears: false, ct);
        var eigen = bilanz.Split.OwnShare;

        if (eigen <= 0m)
        {
            return [];
        }

        var anzahl = bilanz.BillCount;

        return
        [
            new TaxPositionDto
            {
                Section = TaxSectionKind.Krankheit,
                Label = "Eigenanteile Arzt, Klinik, Apotheke",
                Amount = decimal.Round(eigen, 2),
                Evidence = $"{anzahl} {(anzahl == 1 ? "Rechnung" : "Rechnungen")} · aus der PKV-Bilanz",
                Href = "/gesundheit",
            },
        ];
    }

    // ── Buchungen ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ausgaben aus Kategorien, die steuerlich eingeordnet sind.
    /// </summary>
    /// <remarks>
    /// Je Zahlungsempfänger eine Zeile. Dass alles hier aus Kontobuchungen stammt, ist keine
    /// Umsetzungsbequemlichkeit, sondern die Bedingung: Barzahlung erkennt das Finanzamt bei
    /// Handwerkerleistungen nicht an.
    /// </remarks>
    private async Task<List<TaxPositionDto>> BookingsAsync(
        int jahr, TaxCategory art, TaxSectionKind abschnitt, CancellationToken ct)
    {
        var von = new DateOnly(jahr, 1, 1);
        var bis = new DateOnly(jahr, 12, 31);

        var buchungen = await db.Transactions.AsNoTracking()
            .Where(t => t.Category != null && t.Category.TaxCategory == art)
            .Where(t => t.BookingDate >= von && t.BookingDate <= bis && t.Amount < 0)
            .Select(t => new { t.Id, t.Payee, t.Amount, t.BookingDate })
            .ToListAsync(ct);

        if (buchungen.Count == 0)
        {
            return [];
        }

        var belegt = await LinkedAsync(LinkTargetType.Transaction, ct);

        return
        [
            .. buchungen
                .GroupBy(t => t.Payee, StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var vorhanden = g.All(t => belegt.Contains(t.Id));
                    var anzahl = g.Count();

                    // Der Beleg heißt nach seinem Datum, nicht nach dem Empfänger: der steht
                    // schon in der Zeile darüber, und „fehlt: Rechnung Heizungswartung Grau
                    // 2025“ unter „Heizungswartung Grau“ sagt dasselbe zweimal.
                    var wann = anzahl == 1
                        ? GermanFormat.MonthYear(g.First().BookingDate)
                        : jahr.ToString();

                    return new TaxPositionDto
                    {
                        Section = abschnitt,
                        Label = g.Key,
                        Amount = decimal.Round(g.Sum(t => -t.Amount), 2),
                        Evidence = vorhanden
                            ? $"{anzahl} {(anzahl == 1 ? "Beleg" : "Belege")} am Konto"
                            : $"{(anzahl == 1 ? "Rechnung" : anzahl + " Rechnungen")} {wann}",
                        DocumentMissing = !vorhanden,
                        Href = "/konten",
                    };
                }),
        ];
    }

    // ── Entfernungspauschale ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Weg zur Arbeit.
    /// </summary>
    /// <remarks>
    /// <para>Das Musterbeispiel für die Trennung der beiden Kennzeichen: die Position ist
    /// <b>belegt</b> — Entfernung und Arbeitstage stehen im Arbeitsverhältnis — und trotzdem
    /// <b>geschätzt</b>, weil niemand nachgehalten hat, an welchen Tagen der Weg wirklich
    /// anfiel. Sie im Topf „ohne Beleg“ zu führen hätte den Nutzer Belege suchen lassen, die er
    /// längst hat.</para>
    /// <para>Ohne Entfernung oder ohne Arbeitstage entsteht die Position nicht. Eine Pauschale
    /// aus geratener Entfernung wäre keine Schätzung mehr.</para>
    /// </remarks>
    private async Task<List<TaxPositionDto>> CommuteAsync(int jahr, CancellationToken ct)
    {
        var verhaeltnisse = await db.Employments.AsNoTracking().ToListAsync(ct);
        var positionen = new List<TaxPositionDto>();

        foreach (var arbeit in verhaeltnisse)
        {
            if (arbeit.CommuteKilometres is not { } km || arbeit.WorkDaysPerYear is not { } tage)
            {
                continue;
            }

            if (km <= 0m || tage <= 0 || MonthsIn(jahr, arbeit.StartsOn, arbeit.EndsOn) == 0)
            {
                continue;
            }

            // Anteilig, wenn das Verhältnis nicht das ganze Jahr lief.
            var anteil = MonthsIn(jahr, arbeit.StartsOn, arbeit.EndsOn) / 12m;
            var gefahren = (int)Math.Round(tage * anteil, MidpointRounding.AwayFromZero);

            var betrag = decimal.Round(gefahren * DailyRate(km), 2);
            if (betrag <= 0m)
            {
                continue;
            }

            positionen.Add(new TaxPositionDto
            {
                Section = TaxSectionKind.Werbungskosten,
                Label = $"Fahrten zur Arbeit · {GermanFormat.Tage(gefahren)} × {GermanFormat.Quantity(km)} km",
                Amount = betrag,
                Evidence = $"aus Entfernung und Arbeitstagen bei {arbeit.Employer} gerechnet",
                Estimated = true,
                Href = "/arbeit",
            });
        }

        return positionen;
    }

    /// <summary>
    /// Die Pauschale für einen Arbeitstag.
    /// </summary>
    /// <remarks>
    /// Gestaffelt, wie das Gesetz sie kennt: die ersten zwanzig Kilometer zu 0,30 €, jeder
    /// weitere zu 0,38 €. Flach zu rechnen wäre einfacher und läge bei langen Wegen deutlich
    /// daneben.
    /// </remarks>
    private static decimal DailyRate(decimal km)
    {
        var kurz = Math.Min(km, ShortDistanceLimit);
        var lang = Math.Max(0m, km - ShortDistanceLimit);

        return kurz * ShortDistanceRate + lang * LongDistanceRate;
    }

    // ── Rundherum ──────────────────────────────────────────────────────────────────────────

    /// <summary>Die Zielobjekte, an denen ein Dokument hängt.</summary>
    private async Task<HashSet<int>> LinkedAsync(LinkTargetType art, CancellationToken ct)
        => [.. await db.DocumentLinks.AsNoTracking()
            .Where(l => l.TargetType == art)
            .Select(l => l.TargetId)
            .Distinct()
            .ToListAsync(ct)];

    /// <summary>
    /// Die Jahre, für die es überhaupt etwas zu zeigen gibt.
    /// </summary>
    /// <remarks>
    /// Aus den Daten und nicht aus einer festen Liste: ein Jahreswechsler, der auf 2019 springen
    /// lässt und dort nichts findet, behauptet Daten, die es nicht gibt. Das laufende Jahr ist
    /// immer dabei — es füllt sich noch.
    /// </remarks>
    private async Task<List<int>> YearsAsync(CancellationToken ct)
    {
        var ausRechnungen = await db.MedicalBills.AsNoTracking()
            .Select(b => b.BillDate.Year)
            .Distinct()
            .ToListAsync(ct);

        var ausBuchungen = await db.Transactions.AsNoTracking()
            .Where(t => t.Category != null && t.Category.TaxCategory != TaxCategory.None)
            .Select(t => t.BookingDate.Year)
            .Distinct()
            .ToListAsync(ct);

        // **Die Vorsorgeverträge, und das ist der Grund dieser Zeilen.** Bis zum 09.12.2026
        // fragte die Auswahl nur Rechnungen und Buchungen. In der echten Ablage tragen beide
        // ausschließlich das laufende Jahr — die Verträge aber laufen seit Jahren, und der
        // Bericht rechnete für jedes zurückliegende Jahr sechs Positionen aus, die niemand
        // aufschlagen konnte: Die Auswahl bot nur das laufende Jahr an.
        //
        // Der Kommentar oben sagt, ein Jahreswechsler dürfe keine Daten behaupten, die es
        // nicht gibt. Das gilt in beide Richtungen; dies war die andere.
        var vertraege = await db.Policies.AsNoTracking()
            .Where(p => Deductible.Contains(p.Kind))
            .Select(p => new { p.Id, p.StartsOn, p.EndsOn })
            .ToListAsync(ct);

        var heute = clock.Today.Year;

        // Ein Vertrag ohne Beginn zaehlt nur fuer das laufende Jahr. Den Beginn zu raten -
        // etwa auf das erste Jahr der Ablage - boete Jahre an, fuer die nichts spricht.
        var ausVertraegen = vertraege
            .Where(v => v.StartsOn is not null)
            .SelectMany(v => Enumerable.Range(
                v.StartsOn!.Value.Year,
                Math.Max(0, Math.Min(v.EndsOn?.Year ?? heute, heute)
                            - v.StartsOn!.Value.Year + 1)));

        // **Und die Belege, die an diesen Verträgen hängen.** Der Beginn ist das sauberere
        // Merkmal, nur trägt ihn fast kein Vertrag: Am 09.12.2026, nach dem Einspielen der
        // Migrationen, stand er in der echten Ablage bei keinem von zwölf. Ein Beitragsbeleg
        // von 2017 sagt zwar nicht, wann der Vertrag begann — aber sehr wohl, dass es 2017
        // etwas zu berichten gab, und genau das ist die Frage dieser Auswahl.
        //
        // Beides nebeneinander, weil beides andere Lücken hat: Der Beginn kennt auch Jahre
        // ohne Beleg, die Belege kennen auch Verträge ohne Beginn. Wer den Beginn nachträgt,
        // verliert dadurch kein Jahr.
        var belegjahre = await db.DocumentLinks.AsNoTracking()
            .Where(l => l.TargetType == LinkTargetType.Policy
                        && vertraege.Select(v => v.Id).Contains(l.TargetId))
            .Join(db.Documents.AsNoTracking(), l => l.DocumentId, d => d.Id, (_, d) => d)
            .Select(d => (d.DocumentDate ?? DateOnly.FromDateTime(d.CreatedAt)).Year)
            .Distinct()
            .ToListAsync(ct);

        // Die Akten zählen auch: Wer ein Jahr von Hand geöffnet hat, will es wiederfinden,
        // auch wenn daran nichts hängt.
        var ausAkten = await db.TaxYears.AsNoTracking().Select(j => j.Year).ToListAsync(ct);

        return
        [
            .. ausRechnungen
                .Concat(ausBuchungen)
                .Concat(ausVertraegen)
                .Concat(belegjahre)
                .Concat(ausAkten)
                .Append(heute)
                .Distinct()
                .OrderByDescending(j => j),
        ];
    }
}
