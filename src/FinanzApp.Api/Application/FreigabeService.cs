using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Die Freigabe der acht Sachen, die eine haben — an einer Stelle.
/// </summary>
/// <remarks>
/// <para><b>Warum an einer Stelle.</b> Eigentümer und Freigabe sind kein Belang des Fachmoduls,
/// in dem die Sache zufällig wohnt. Wer wissen will, was im Haushalt offen und was verschlossen
/// ist, soll nicht acht Screens abgehen müssen — und wer eine Sache verschließt, soll dabei
/// sehen, was sonst noch offen liegt.</para>
/// <para><b>Das Konto fehlt mit Absicht.</b> Es hat seine eigene Bedienung auf dem
/// Benutzerscreen, und die kennt zwei Dinge, die keine andere Sache kennt: das
/// Gemeinschaftskonto und einen Freigabe-Tag, der für Eigentümer und Freigegebenen verschieden
/// lautet.</para>
/// <para><b>Geschrieben wird über das Speichern, nicht hier.</b> Jeder Handgriff dieses
/// Dienstes ist eine Rechteänderung; der Wächter in <c>SaveChanges</c> verlangt dafür
/// <see cref="AccessLevel.Manage"/> und das Protokoll hält sie fest. Dieser Dienst prüft
/// deshalb nur, was der Wächter nicht prüfen kann: ob das Ergebnis überhaupt sinnvoll ist.</para>
/// </remarks>
public sealed class FreigabeService(FinanzAppDbContext db)
{
    /// <summary>
    /// Wie viele Sachen je Art mitkommen.
    /// </summary>
    /// <remarks>
    /// Belege gibt es tausende. Eine Liste, die stillschweigend abschneidet, wäre bei Rechten
    /// das Letzte — darum steht die Zahl im Vertrag und auf dem Schirm, und daneben, wie viele
    /// es insgesamt gibt.
    /// </remarks>
    public const int Hoechstmenge = 50;

    /// <summary>Eine Sache, auf das Wesentliche heruntergeholt.</summary>
    private sealed record Roh(int Id, string Bezeichnung, int? OwnerUserId, SharingMode Sharing);

    /// <summary>Eine Freigabezeile, auf das Wesentliche heruntergeholt.</summary>
    private sealed record RohFreigabe(int SacheId, int UserId, string Name, AccessLevel Level);

    // ── Lesen ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Alles, was der Angemeldete sieht, nach Art geordnet.</summary>
    public async Task<FreigabenDto> GetAsync(CancellationToken ct = default)
    {
        List<ArtDto> arten = [];

        foreach (var art in Ressourcennamen.Arten)
        {
            arten.Add(await ArtAsync(art, ct));
        }

        return new FreigabenDto { Arten = arten, Hoechstmenge = Hoechstmenge };
    }

    private async Task<ArtDto> ArtAsync(Ressourcenart art, CancellationToken ct)
    {
        var alle = Sachen(art);
        var gesamt = await alle.CountAsync(ct);
        var roh = await alle.Take(Hoechstmenge).ToListAsync(ct);

        return new ArtDto
        {
            Art = art,
            Name = Ressourcennamen.Mehrzahl(art),
            Gesamt = gesamt,
            Sachen = await AusfuellenAsync(art, roh, ct),
        };
    }

    /// <summary>
    /// Zu den Sachen die Freigaben, die Namen und die eigene Stufe.
    /// </summary>
    /// <remarks>
    /// Eine Abfrage je Art und nicht eine je Sache. Bei fünfzig Belegen wären das sonst
    /// hundertfünfzig Abfragen für einen Schirm.
    /// </remarks>
    private async Task<IReadOnlyList<SacheDto>> AusfuellenAsync(
        Ressourcenart art, List<Roh> roh, CancellationToken ct)
    {
        if (roh.Count == 0)
        {
            return [];
        }

        var ids = roh.Select(s => s.Id).ToList();
        var freigaben = (await Freigaben(art, ids).ToListAsync(ct))
            .ToLookup(f => f.SacheId);

        // Zugaenge tragen keinen Abfragefilter — der Haushalt steht deshalb ausdruecklich da.
        var namen = await db.Users.AsNoTracking()
            .Where(u => u.HouseholdId == db.CurrentHouseholdId)
            .ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        // Dieselbe Kaskade, die der Wächter beim Speichern fragt. Ein Schalter, den der Server
        // danach abweist, ist schlimmer als keiner.
        var stufen = new Zugriffswaechter(db).Stufen(Ressource(art), ids);

        return
        [
            .. roh.Select(s => new SacheDto
            {
                Art = art,
                Id = s.Id,
                Bezeichnung = s.Bezeichnung,
                OwnerUserId = s.OwnerUserId,
                OwnerName = s.OwnerUserId is { } wer && namen.TryGetValue(wer, out var name)
                    ? name
                    : null,
                Sharing = s.Sharing,
                Shares =
                [
                    .. freigaben[s.Id]
                        .OrderBy(f => f.Name, StringComparer.CurrentCulture)
                        .Select(f => new FreigabeDto(f.UserId, f.Name, f.Level)),
                ],
                DarfVerwalten = stufen.TryGetValue(s.Id, out var stufe)
                                && stufe >= AccessLevel.Manage,
            }),
        ];
    }

    // ── Ändern ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Für wen die Sache grundsätzlich offensteht.
    /// </summary>
    /// <remarks>
    /// <para><c>Named</c> wird abgewiesen, und zwar nicht aus Vorsicht: Für diese acht Sachen
    /// fragt der Abfragefilter „Haushalt? Eigentümer? benannt?“, und für die letzten beiden
    /// Fälle antwortet er gleich. Ein dritter Zustand ohne dritte Wirkung wäre eine Angabe, die
    /// niemand nachprüfen kann. Wer benannt ist, steht in der Freigabeliste.</para>
    /// <para>Eine Sache ohne Eigentümer lässt sich nicht verschließen. Sie gehörte dann
    /// niemandem und stünde niemandem offen — außer den namentlich Berechtigten, und wenn es
    /// keine gibt, verschwände sie für alle.</para>
    /// </remarks>
    public async Task<SacheDto> SetSharingAsync(
        Ressourcenart art, int id, SharingMode modus, CancellationToken ct = default)
    {
        if (modus is not (SharingMode.Household or SharingMode.Private))
        {
            throw new RuleViolationException(
                "Eine Sache steht entweder dem Haushalt offen oder nur ihrem Eigentümer. "
                + "Wer darüber hinaus heran darf, steht in der Freigabeliste.");
        }

        var sache = await SacheAsync(art, id, ct);

        if (modus == SharingMode.Private && sache.OwnerUserId is null)
        {
            throw new RuleViolationException(
                "Diese Sache hat keinen Eigentümer. Ohne einen wäre „nur ich“ niemand — "
                + "trag zuerst einen Eigentümer ein.");
        }

        sache.Sharing = modus;
        await db.SaveChangesAsync(ct);
        return await EinzelnAsync(art, id, ct);
    }

    /// <summary>
    /// Wem die Sache gehört — oder mit <c>null</c>: niemandem mehr.
    /// </summary>
    /// <remarks>
    /// Abgeben geht nur, solange die Sache dem Haushalt offensteht. Sonst bliebe eine
    /// verschlossene Sache ohne Eigentümer zurück, und die sähe niemand mehr außer den
    /// namentlich Berechtigten.
    /// </remarks>
    public async Task<SacheDto> SetOwnerAsync(
        Ressourcenart art, int id, int? userId, CancellationToken ct = default)
    {
        var sache = await SacheAsync(art, id, ct);

        if (userId is null && sache.Sharing != SharingMode.Household)
        {
            throw new RuleViolationException(
                "Eine verschlossene Sache braucht einen Eigentümer. Stell sie zuerst "
                + "dem Haushalt offen.");
        }

        if (userId is { } wer && !await ImHaushaltAsync(wer, ct))
        {
            throw new RuleViolationException("Diesen Zugang gibt es in diesem Haushalt nicht.");
        }

        sache.OwnerUserId = userId;
        await db.SaveChangesAsync(ct);
        return await EinzelnAsync(art, id, ct);
    }

    /// <summary>
    /// Eine namentliche Freigabe setzen — oder mit <c>null</c> herausnehmen.
    /// </summary>
    /// <remarks>
    /// <see cref="AccessLevel.None"/> wird abgewiesen, wie an der Kontofreigabe: Wer nichts
    /// darf, gehört aus der Liste heraus. Eine Zeile, die „nichts“ sagt, stünde in jeder
    /// Aufzählung der Freigaben mit drin und sähe aus wie eine.
    /// </remarks>
    public async Task<SacheDto> SetShareAsync(
        Ressourcenart art, int id, int userId, AccessLevel? stufe, CancellationToken ct = default)
    {
        if (stufe == AccessLevel.None)
        {
            throw new RuleViolationException(
                "Wer nichts darf, gehört aus der Freigabe heraus — nicht auf die Stufe „nichts“.");
        }

        // Dass es die Sache gibt und der Angemeldete sie sieht, steht vor allem anderen.
        _ = await SacheAsync(art, id, ct);

        var vorhanden = await FreigabeAsync(art, id, userId, ct);

        if (stufe is null)
        {
            if (vorhanden is not null)
            {
                db.Remove(vorhanden);
                await db.SaveChangesAsync(ct);
            }

            return await EinzelnAsync(art, id, ct);
        }

        if (!await ImHaushaltAsync(userId, ct))
        {
            throw new RuleViolationException("Diesen Zugang gibt es in diesem Haushalt nicht.");
        }

        if (vorhanden is null)
        {
            // Der Haushalt wird beim Speichern gestempelt, wie bei jeder Fachzeile.
            var neu = NeueFreigabe(art, id, userId);
            neu.UserId = userId;
            neu.Level = stufe.Value;
            neu.GrantedAt = db.Jetzt();
            neu.GrantedByUserId = db.CurrentUserId == 0 ? null : db.CurrentUserId;
            db.Add(neu);
        }
        else
        {
            vorhanden.Level = stufe.Value;
        }

        await db.SaveChangesAsync(ct);
        return await EinzelnAsync(art, id, ct);
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private async Task<bool> ImHaushaltAsync(int userId, CancellationToken ct)
        => await db.Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId && u.HouseholdId == db.CurrentHouseholdId, ct);

    /// <summary>
    /// Eine einzelne Sache nach einem Handgriff — auch dann, wenn er sie dem Angemeldeten
    /// gerade genommen hat.
    /// </summary>
    /// <remarks>
    /// <para>Wer einen fremden Vertrag auf „nur der Eigentümer“ stellt, sieht ihn danach selbst
    /// nicht mehr: Der Abfragefilter fragt Haushalt, Eigentum und Freigabe, und auf keines
    /// davon trifft er noch zu. Die erste Fassung las nur durch den Filter zurück und antwortete
    /// dann „Diese Sache gibt es nicht“ — <b>nachdem</b> sie die Änderung geschrieben hatte.
    /// Der Haushalt sah eine Absage und einen unveränderten Schirm, und im Hintergrund stand
    /// die Änderung.</para>
    /// <para>Darum zweimal gelesen: einmal durch den Filter, für die Frage, ob es noch zu sehen
    /// ist, und einmal ohne, für den Zustand. Der zweite Blick bleibt beim eigenen Haushalt —
    /// er ist eine Auskunft über das, was der Aufrufer eben selbst getan hat, und sonst
    /// nichts.</para>
    /// </remarks>
    private async Task<SacheDto> EinzelnAsync(Ressourcenart art, int id, CancellationToken ct)
    {
        var sichtbar = await Sachen(art, id).AnyAsync(ct);
        var roh = await Sachen(art, id, ohneFilter: true).ToListAsync(ct);
        var gefuellt = await AusfuellenAsync(art, roh, ct);

        return gefuellt.Count == 1
            ? gefuellt[0] with { Sichtbar = sichtbar }
            : throw new RuleViolationException("Diese Sache gibt es nicht.");
    }

    /// <summary>
    /// Die Sache zum Ändern — oder eine Absage.
    /// </summary>
    /// <remarks>
    /// Der Abfragefilter hat hier schon entschieden: Was der Angemeldete nicht sieht, findet er
    /// auch nicht. Die Absage lautet darum gleich für „gibt es nicht“ und „geht Sie nichts an“.
    /// </remarks>
    private async Task<IGeteilteSache> SacheAsync(Ressourcenart art, int id, CancellationToken ct)
        => await (art switch
        {
            Ressourcenart.Vertrag => AlsSache(db.Policies.FirstOrDefaultAsync(x => x.Id == id, ct)),
            Ressourcenart.Fahrzeug => AlsSache(db.Vehicles.FirstOrDefaultAsync(x => x.Id == id, ct)),
            Ressourcenart.Darlehen => AlsSache(db.Loans.FirstOrDefaultAsync(x => x.Id == id, ct)),
            Ressourcenart.Depot => AlsSache(db.Depots.FirstOrDefaultAsync(x => x.Id == id, ct)),
            Ressourcenart.Anschaffung => AlsSache(db.Purchases.FirstOrDefaultAsync(x => x.Id == id, ct)),
            Ressourcenart.Arbeitsverhaeltnis
                => AlsSache(db.Employments.FirstOrDefaultAsync(x => x.Id == id, ct)),
            Ressourcenart.Arztrechnung
                => AlsSache(db.MedicalBills.FirstOrDefaultAsync(x => x.Id == id, ct)),
            Ressourcenart.Beleg => AlsSache(db.Documents.FirstOrDefaultAsync(x => x.Id == id, ct)),
            _ => throw new RuleViolationException("Diese Art von Sache gibt es nicht."),
        }) ?? throw new RuleViolationException("Diese Sache gibt es nicht.");

    /// <summary>Dieselbe Aufgabe, nur mit der gemeinsamen Sprache als Ergebnis.</summary>
    private static async Task<IGeteilteSache?> AlsSache<T>(Task<T?> aufgabe)
        where T : class, IGeteilteSache
        => await aufgabe;

    private async Task<Freigabe?> FreigabeAsync(
        Ressourcenart art, int id, int userId, CancellationToken ct)
        => await (art switch
        {
            Ressourcenart.Vertrag => AlsFreigabe(db.PolicyShares
                .FirstOrDefaultAsync(f => f.PolicyId == id && f.UserId == userId, ct)),
            Ressourcenart.Fahrzeug => AlsFreigabe(db.VehicleShares
                .FirstOrDefaultAsync(f => f.VehicleId == id && f.UserId == userId, ct)),
            Ressourcenart.Darlehen => AlsFreigabe(db.LoanShares
                .FirstOrDefaultAsync(f => f.LoanId == id && f.UserId == userId, ct)),
            Ressourcenart.Depot => AlsFreigabe(db.DepotShares
                .FirstOrDefaultAsync(f => f.DepotId == id && f.UserId == userId, ct)),
            Ressourcenart.Anschaffung => AlsFreigabe(db.PurchaseShares
                .FirstOrDefaultAsync(f => f.PurchaseId == id && f.UserId == userId, ct)),
            Ressourcenart.Arbeitsverhaeltnis => AlsFreigabe(db.EmploymentShares
                .FirstOrDefaultAsync(f => f.EmploymentId == id && f.UserId == userId, ct)),
            Ressourcenart.Arztrechnung => AlsFreigabe(db.MedicalBillShares
                .FirstOrDefaultAsync(f => f.MedicalBillId == id && f.UserId == userId, ct)),
            Ressourcenart.Beleg => AlsFreigabe(db.DocumentShares
                .FirstOrDefaultAsync(f => f.DocumentId == id && f.UserId == userId, ct)),
            _ => throw new RuleViolationException("Diese Art von Sache gibt es nicht."),
        });

    private static async Task<Freigabe?> AlsFreigabe<T>(Task<T?> aufgabe)
        where T : Freigabe
        => await aufgabe;

    private static Freigabe NeueFreigabe(Ressourcenart art, int id, int userId) => art switch
    {
        Ressourcenart.Vertrag => new PolicyShare { PolicyId = id },
        Ressourcenart.Fahrzeug => new VehicleShare { VehicleId = id },
        Ressourcenart.Darlehen => new LoanShare { LoanId = id },
        Ressourcenart.Depot => new DepotShare { DepotId = id },
        Ressourcenart.Anschaffung => new PurchaseShare { PurchaseId = id },
        Ressourcenart.Arbeitsverhaeltnis => new EmploymentShare { EmploymentId = id },
        Ressourcenart.Arztrechnung => new MedicalBillShare { MedicalBillId = id },
        Ressourcenart.Beleg => new DocumentShare { DocumentId = id },
        _ => throw new RuleViolationException("Diese Art von Sache gibt es nicht."),
    };

    /// <summary>
    /// Die Ressource, die der Wächter kennt.
    /// </summary>
    /// <remarks>
    /// Das ist dieselbe Zuordnung wie in <see cref="NeueFreigabe"/>, nur aus der anderen
    /// Richtung. Sie steht nicht in einer Liste nebeneinander, weil eine Liste von acht
    /// Dreierzeilen genau dann falsch wird, wenn jemand eine Spalte übersieht — ein
    /// <c>switch</c> ohne Zweig baut dagegen nicht.
    /// </remarks>
    private static Type Ressource(Ressourcenart art) => art switch
    {
        Ressourcenart.Vertrag => typeof(Policy),
        Ressourcenart.Fahrzeug => typeof(Vehicle),
        Ressourcenart.Darlehen => typeof(Loan),
        Ressourcenart.Depot => typeof(Depot),
        Ressourcenart.Anschaffung => typeof(Purchase),
        Ressourcenart.Arbeitsverhaeltnis => typeof(Employment),
        Ressourcenart.Arztrechnung => typeof(MedicalBill),
        Ressourcenart.Beleg => typeof(Document),
        _ => throw new RuleViolationException("Diese Art von Sache gibt es nicht."),
    };

    /// <summary>
    /// Die Sachen einer Art, wie der Angemeldete sie sieht.
    /// </summary>
    /// <remarks>
    /// Der Abfragefilter steht schon davor — hier wird nichts noch einmal geprüft. Was jemand
    /// nicht sehen darf, kommt gar nicht erst an.
    /// </remarks>
    private IQueryable<Roh> Sachen(
        Ressourcenart art, int? nur = null, bool ohneFilter = false) => art switch
    {
        Ressourcenart.Vertrag => Vorbereiten(db.Policies.AsNoTracking(), nur, ohneFilter)
            .Select(x => new Roh(x.Id, x.Name, x.OwnerUserId, x.Sharing)),
        Ressourcenart.Fahrzeug => Vorbereiten(db.Vehicles.AsNoTracking(), nur, ohneFilter)
            .Select(x => new Roh(x.Id, x.Name, x.OwnerUserId, x.Sharing)),
        Ressourcenart.Darlehen => Vorbereiten(db.Loans.AsNoTracking(), nur, ohneFilter)
            .Select(x => new Roh(x.Id, x.Name, x.OwnerUserId, x.Sharing)),
        Ressourcenart.Depot => Vorbereiten(db.Depots.AsNoTracking(), nur, ohneFilter)
            .Select(x => new Roh(x.Id, x.Name, x.OwnerUserId, x.Sharing)),
        Ressourcenart.Anschaffung => Vorbereiten(db.Purchases.AsNoTracking(), nur, ohneFilter)
            .Select(x => new Roh(x.Id, x.Name, x.OwnerUserId, x.Sharing)),
        Ressourcenart.Arbeitsverhaeltnis => Vorbereiten(db.Employments.AsNoTracking(), nur, ohneFilter)
            .Select(x => new Roh(x.Id, x.Employer, x.OwnerUserId, x.Sharing)),
        Ressourcenart.Arztrechnung => Vorbereiten(db.MedicalBills.AsNoTracking(), nur, ohneFilter)
            .Select(x => new Roh(x.Id, x.Provider, x.OwnerUserId, x.Sharing)),
        Ressourcenart.Beleg => Vorbereiten(db.Documents.AsNoTracking(), nur, ohneFilter)
            // Ausgeschrieben und nicht ueber Zugriff.Modus: Hier wird weitergefiltert und
            // sortiert, und eine Abfrage, deren Projektion nur im Speicher laeuft, laesst sich
            // danach nicht mehr zusammensetzen. Dass beide Stellen dasselbe sagen, haelt eine
            // Pruefung fest.
            .Select(x => new Roh(x.Id, x.Title, x.OwnerUserId,
                x.Sharing == DocumentSharing.Private
                    ? SharingMode.Private
                    : SharingMode.Household)),
        _ => throw new RuleViolationException("Diese Art von Sache gibt es nicht."),
    };

    /// <summary>
    /// Eine Sache oder alle, jüngste zuerst — vor der Projektion.
    /// </summary>
    /// <remarks>
    /// <b>Vor</b> der Projektion, und das ist kein Geschmack: Nach ihr steht in der Abfrage
    /// <c>new Roh(...).Id</c>, und das übersetzt kein Anbieter in SQL. Die erste Fassung
    /// sortierte danach und fiel bei jedem Aufruf um.
    /// </remarks>
    private IQueryable<T> Vorbereiten<T>(IQueryable<T> quelle, int? nur, bool ohneFilter)
        where T : class, IGeteilteSache
    {
        // Ohne Filter heißt nicht ohne Haushalt. Der Mandant bleibt, er wird nur ausgeschrieben
        // statt untergeschoben — sonst stünde hier eine Abfrage über alle Haushalte.
        var alle = ohneFilter
            ? quelle.IgnoreQueryFilters().Where(x => x.HouseholdId == db.CurrentHouseholdId)
            : quelle;

        return (nur is { } id ? alle.Where(x => x.Id == id) : alle)

            // Die jüngste zuerst: Was gerade angelegt wurde, will man am ehesten noch
            // einstellen.
            .OrderByDescending(x => x.Id);
    }

    private IQueryable<RohFreigabe> Freigaben(Ressourcenart art, List<int> ids) => art switch
    {
        Ressourcenart.Vertrag => db.PolicyShares.AsNoTracking()
            .Where(f => ids.Contains(f.PolicyId))
            .Select(f => new RohFreigabe(f.PolicyId, f.UserId, f.User!.Name, f.Level)),
        Ressourcenart.Fahrzeug => db.VehicleShares.AsNoTracking()
            .Where(f => ids.Contains(f.VehicleId))
            .Select(f => new RohFreigabe(f.VehicleId, f.UserId, f.User!.Name, f.Level)),
        Ressourcenart.Darlehen => db.LoanShares.AsNoTracking()
            .Where(f => ids.Contains(f.LoanId))
            .Select(f => new RohFreigabe(f.LoanId, f.UserId, f.User!.Name, f.Level)),
        Ressourcenart.Depot => db.DepotShares.AsNoTracking()
            .Where(f => ids.Contains(f.DepotId))
            .Select(f => new RohFreigabe(f.DepotId, f.UserId, f.User!.Name, f.Level)),
        Ressourcenart.Anschaffung => db.PurchaseShares.AsNoTracking()
            .Where(f => ids.Contains(f.PurchaseId))
            .Select(f => new RohFreigabe(f.PurchaseId, f.UserId, f.User!.Name, f.Level)),
        Ressourcenart.Arbeitsverhaeltnis => db.EmploymentShares.AsNoTracking()
            .Where(f => ids.Contains(f.EmploymentId))
            .Select(f => new RohFreigabe(f.EmploymentId, f.UserId, f.User!.Name, f.Level)),
        Ressourcenart.Arztrechnung => db.MedicalBillShares.AsNoTracking()
            .Where(f => ids.Contains(f.MedicalBillId))
            .Select(f => new RohFreigabe(f.MedicalBillId, f.UserId, f.User!.Name, f.Level)),
        Ressourcenart.Beleg => db.DocumentShares.AsNoTracking()
            .Where(f => ids.Contains(f.DocumentId))
            .Select(f => new RohFreigabe(f.DocumentId, f.UserId, f.User!.Name, f.Level)),
        _ => throw new RuleViolationException("Diese Art von Sache gibt es nicht."),
    };
}
