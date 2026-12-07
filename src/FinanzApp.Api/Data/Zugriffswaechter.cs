using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Data;

/// <summary>
/// Darf der angemeldete Benutzer das ändern, was er gerade ändern will?
/// </summary>
/// <remarks>
/// <para><b>Lesen und Schreiben sind zwei Wege.</b> Den Lesezugriff setzt der Abfragefilter
/// durch — wer nichts tut, bekommt ihn. Beim Schreiben ist es umgekehrt: Wer nichts tut, prüft
/// nicht. Der Entwurf schlägt dafür einen Wächter vor, den jeder ändernde Dienst aufruft; hier
/// steht er stattdessen im Speichern, aus demselben Grund wie das Protokoll. 35 Dienste ändern
/// Daten, und der eine, der den Aufruf vergisst, fällt niemandem auf, solange alle alles
/// dürfen.</para>
/// <para><b>Ohne angemeldeten Benutzer wird nicht geprüft.</b> Einrichtung, Wanderungen und
/// Hintergrunddienste haben keine Rolle und arbeiten ungeprüft — sie kommen nicht aus dem Netz.
/// Für eine Anfrage aus dem Netz setzt die Middleware die Rolle immer.</para>
/// </remarks>
internal sealed class Zugriffswaechter(FinanzAppDbContext db)
{
    /// <summary>
    /// Welche Ressource über eine Zeile bestimmt, und über welchen Fremdschlüssel sie zu finden ist.
    /// </summary>
    /// <remarks>
    /// <para>Eine zweite Liste neben der Einordnung in <see cref="Sichtbarkeit"/> — und zwei
    /// Listen können auseinanderlaufen. Dagegen steht eine Prüfung, die beide vergleicht: Was
    /// die Einordnung einer Ressource unterstellt, muss hier stehen, und umgekehrt.</para>
    /// <para>Warum überhaupt zwei: Die Einordnung trägt einen Ausdruck für die Abfrage, hier
    /// wird eine einzelne Zeile nachgeschlagen. Das sind zwei verschiedene Fragen an dieselbe
    /// Beziehung.</para>
    /// </remarks>
    private static readonly Dictionary<Type, (Type Ressource, string? Fremdschluessel)> Regiert = new()
    {
        [typeof(Account)] = (typeof(Account), null),
        [typeof(Document)] = (typeof(Document), null),
        [typeof(Transaction)] = (typeof(Account), nameof(Transaction.AccountId)),
        [typeof(BalanceCheckpoint)] = (typeof(Account), nameof(BalanceCheckpoint.AccountId)),

        // Die Freigabeliste eines Kontos ist selbst ein Recht. Sie zu ändern verlangt darum
        // Manage an dem Konto und nicht bloß Write — sonst trüge sich jeder ein, der schreiben
        // darf, und die Freigabe wäre keine.
        [typeof(AccountShare)] = (typeof(Account), nameof(AccountShare.AccountId)),
    };

    private Dictionary<AppModule, AccessLevel>? modulrechte;

    /// <summary>Die Zeilenarten, über die eine Ressource bestimmt.</summary>
    public static IReadOnlyCollection<Type> Regierte => Regiert.Keys;

    /// <summary>Wer über diese Zeilenart bestimmt — oder <c>null</c>, wenn niemand.</summary>
    public static (Type Ressource, string? Fremdschluessel)? Regierung(Type art)
        => Regiert.TryGetValue(art, out var regierung) ? regierung : null;

    /// <summary>
    /// Die Stufen, die der angemeldete Benutzer an den genannten Ressourcen hat.
    /// </summary>
    /// <remarks>
    /// Eine Abfrage je Ressourcenart und nicht eine je Zeile — ein Einlesen von tausend
    /// Buchungen betrifft ein Konto, nicht tausend. Was nicht gefunden wird, fehlt im Ergebnis;
    /// der Aufrufer liest das als <see cref="AccessLevel.None"/>, und das ist richtig: Eine
    /// Ressource, die es nicht gibt, darf niemand ändern.
    /// </remarks>
    public IReadOnlyDictionary<int, AccessLevel> Stufen(Type ressource, IReadOnlyCollection<int> ids)
        => ressource == typeof(Account) ? Konten(ids)
         : ressource == typeof(Document) ? Belege(ids)
         : throw new InvalidOperationException(
             $"Für {ressource.Name} ist nicht hinterlegt, wie sich die Zugriffsstufe ergibt.");

    private Dictionary<int, AccessLevel> Konten(IReadOnlyCollection<int> ids)
    {
        var ich = db.CurrentUserId;

        return db.Accounts.IgnoreQueryFilters()
            .Where(a => ids.Contains(a.Id))
            .Select(a => new
            {
                a.Id,
                a.HouseholdId,
                a.OwnerUserId,
                a.Sharing,

                // Die Freigabe dieses einen Benutzers, sofern es eine gibt. Fehlt sie, bleibt
                // der Wert leer — und das heißt „nichts eingetragen, frag weiter", nicht „nichts
                // erlaubt".
                Freigabe = a.Shares
                    .Where(s => s.UserId == ich)
                    .Select(s => (AccessLevel?)s.Level)
                    .FirstOrDefault(),
            })
            .AsEnumerable()
            .ToDictionary(a => a.Id, a => Zugriff.Aufloesen(Lage(
                a.HouseholdId, a.OwnerUserId, Zugriff.Modus(a.Sharing), a.Freigabe,
                AppModule.Finanzen)));
    }

    private Dictionary<int, AccessLevel> Belege(IReadOnlyCollection<int> ids)
        => db.Documents.IgnoreQueryFilters()
            .Where(d => ids.Contains(d.Id))
            .Select(d => new { d.Id, d.HouseholdId, d.OwnerUserId, d.Sharing })
            .AsEnumerable()

            // Belege haben noch keine Freigabeliste — die kommt mit Stufe 5. Bis dahin gibt es
            // für sie keine ausdrückliche Freigabe, und Regel 2 der Kaskade greift nie.
            .ToDictionary(d => d.Id, d => Zugriff.Aufloesen(Lage(
                d.HouseholdId, d.OwnerUserId, Zugriff.Modus(d.Sharing), null,
                AppModule.Dokumente)));

    private Zugriffslage Lage(
        int haushalt, int? eigentuemer, SharingMode freigabestufe,
        AccessLevel? freigabe, AppModule modul) => new()
    {
        ImHaushalt = haushalt == db.CurrentHouseholdId,
        Freigabe = freigabe,

        // Die 0 steht für „niemand angemeldet". Ein Konto ohne Eigentümer gehört dann nicht
        // etwa dem Niemand, sondern niemandem.
        IstEigentuemer = db.CurrentUserId != 0 && eigentuemer == db.CurrentUserId,
        Freigabestufe = freigabestufe,
        Modulrecht = Modulrecht(modul),
        Rolle = db.CurrentUserRole ?? default,
    };

    /// <summary>Das Modulrecht des angemeldeten Benutzers — einmal geholt, dann gemerkt.</summary>
    private AccessLevel? Modulrecht(AppModule modul)
    {
        modulrechte ??= db.ModulePermissions
            .Where(m => m.UserId == db.CurrentUserId)
            .ToDictionary(m => m.Module, m => m.Level);

        return modulrechte.TryGetValue(modul, out var stufe) ? stufe : null;
    }
}
