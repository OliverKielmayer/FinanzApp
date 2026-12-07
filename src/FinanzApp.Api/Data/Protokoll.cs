using System.Globalization;
using FinanzApp.Api.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace FinanzApp.Api.Data;

/// <summary>
/// Was ins Protokoll kommt — und was nicht.
/// </summary>
/// <remarks>
/// <para><b>Eine kurze, feste Liste.</b> Festgehalten werden Rechteänderungen, nichts sonst. Ein
/// Protokoll, in dem jede Buchung steht, ist nach zwei Wochen unlesbar; ein unlesbares Protokoll
/// schützt niemanden. Lesezugriffe werden <em>nicht</em> festgehalten — das wäre eine eigene
/// Entscheidung mit eigenen Kosten.</para>
/// <para><b>Zwei Arten von Einträgen.</b> Bei den Freigabetabellen ist die ganze Zeile ein Recht;
/// dort zählt Anlegen, Ändern und Löschen. Bei Konto und Beleg ist nur ein Teil der Zeile ein
/// Recht — wer ein Konto anlegt, tut nichts Rechterelevantes, wer es von „privat" auf „Haushalt"
/// stellt, schon. Dort werden darum nur die benannten Felder beobachtet.</para>
/// <para><b>Dass hier Werte im Klartext landen, ist bedacht.</b> Alle beobachteten Felder sind
/// Kennungen und Stufen. Käme eine Tabelle mit Freitext oder Beträgen in die ganze-Zeile-Liste,
/// stünde deren Inhalt im Protokoll — darum hält eine Prüfung diese Liste namentlich fest.</para>
/// </remarks>
internal static class Protokoll
{
    /// <summary>
    /// Die beobachteten Tabellen. Leere Feldliste heißt: Die ganze Zeile ist ein Recht.
    /// </summary>
    private static readonly Dictionary<Type, string[]> Beobachtet = new()
    {
        // Die ganze Zeile ist ein Recht.
        [typeof(AccountShare)] = [],
        [typeof(PropertyShare)] = [],
        [typeof(ModulePermission)] = [],

        // Nur ein Teil der Zeile. Das Anlegen und Löschen eines Kontos oder Belegs ist Alltag
        // und gehört nicht hierher; das Umstellen seiner Freigabe oder seines Eigentümers schon.
        [typeof(Account)] = [nameof(Account.Sharing), nameof(Account.OwnerUserId)],
        [typeof(Document)] = [nameof(Document.Sharing), nameof(Document.OwnerUserId)],
    };

    /// <summary>Die Tabellen, deren ganze Zeile ein Recht ist.</summary>
    public static IReadOnlyCollection<Type> GanzeZeile
        => [.. Beobachtet.Where(x => x.Value.Length == 0).Select(x => x.Key)];

    /// <summary>Die Tabellen, an denen nur einzelne Felder beobachtet werden.</summary>
    public static IReadOnlyDictionary<Type, string[]> EinzelneFelder
        => Beobachtet.Where(x => x.Value.Length > 0).ToDictionary(x => x.Key, x => x.Value);

    /// <summary>
    /// Der Protokolleintrag zu einer anstehenden Änderung — oder <c>null</c>, wenn nichts
    /// Rechterelevantes geschieht.
    /// </summary>
    /// <remarks>
    /// Muss <b>vor</b> dem Speichern gerufen werden: Danach sind gelöschte Einträge abgehängt
    /// und die ursprünglichen Werte fort. Bei neu angelegten Zeilen steht die Kennung noch auf 0
    /// und wird nach dem Speichern nachgetragen.
    /// </remarks>
    public static AuditEntry? Eintrag(EntityEntry eintrag, DateTime jetzt, int? handelnder)
    {
        if (!Beobachtet.TryGetValue(eintrag.Metadata.ClrType, out var felder))
        {
            return null;
        }

        var ganzeZeile = felder.Length == 0;

        var (aktion, detail) = eintrag.State switch
        {
            EntityState.Added when ganzeZeile
                => (AuditAction.Created, Alle(eintrag, alteWerte: false)),
            EntityState.Deleted when ganzeZeile
                => (AuditAction.Removed, Alle(eintrag, alteWerte: true)),
            EntityState.Modified
                => (AuditAction.Changed, Geaenderte(eintrag, ganzeZeile ? null : felder)),
            _ => (default(AuditAction), null),
        };

        // Eine Änderung, die kein beobachtetes Feld berührt, ist keine Rechteänderung.
        if (detail is null)
        {
            return null;
        }

        return new AuditEntry
        {
            HouseholdId = eintrag.Entity is IHouseholdOwned besitzer ? besitzer.HouseholdId : 0,
            At = jetzt,

            // Die 0 steht im Kontext für „niemand angemeldet" — Einrichtung, Wanderung,
            // Hintergrunddienst. Daraus einen Benutzer Nummer 0 zu machen wäre eine Erfindung.
            ActorUserId = handelnder is > 0 ? handelnder : null,
            Action = aktion,
            Subject = eintrag.Metadata.ClrType.Name,
            SubjectId = eintrag.Properties.FirstOrDefault(p => p.Metadata.Name == "Id")
                ?.CurrentValue as int? ?? 0,
            Detail = detail,
        };
    }

    /// <summary>Alle Felder einer Zeile, bis auf die, die nichts aussagen.</summary>
    private static string Alle(EntityEntry eintrag, bool alteWerte)
        => string.Join(", ", eintrag.Properties
            .Where(p => p.Metadata.Name is not ("Id" or "HouseholdId"))
            .Select(p => $"{p.Metadata.Name}: {Zeigen(alteWerte ? p.OriginalValue : p.CurrentValue)}"));

    /// <summary>
    /// Die geänderten Felder mit altem und neuem Wert — oder <c>null</c>, wenn keines der
    /// beobachteten dabei ist.
    /// </summary>
    private static string? Geaenderte(EntityEntry eintrag, string[]? nur)
    {
        var betroffen = eintrag.Properties
            .Where(p => p.IsModified)
            .Where(p => nur is null ? p.Metadata.Name is not ("Id" or "HouseholdId")
                                    : nur.Contains(p.Metadata.Name))
            .Select(p => $"{p.Metadata.Name}: {Zeigen(p.OriginalValue)} → {Zeigen(p.CurrentValue)}")
            .ToList();

        return betroffen.Count == 0 ? null : string.Join(", ", betroffen);
    }

    private static string Zeigen(object? wert) => wert switch
    {
        null => "(leer)",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => wert.ToString() ?? "(leer)",
    };
}
