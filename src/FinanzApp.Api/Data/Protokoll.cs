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
/// <para><b>Zwei Fragen je Tabelle.</b> Ob das Anlegen und Löschen einer Zeile für sich schon ein
/// Recht ändert — bei einer Freigabezeile ja, bei einem Konto nein —, und welche <em>Felder</em>
/// ein Recht tragen. Beides steht nebeneinander in <see cref="Beobachtet"/>.</para>
/// <para><b>Nur die genannten Felder werden geschrieben, auch beim Anlegen und Löschen.</b> Das
/// war einmal anders, und das war ein Fehler: Eine Freigabezeile trägt neben dem Recht auch ein
/// monatliches Soll, ein Objektanteil einen Betrag. Wer die ganze Zeile protokollierte, schrieb
/// Beträge in ein Protokoll, das Kennungen und Stufen festhalten soll. Dass hier nichts anderes
/// als Kennungen, Stufen und Daten landen kann, hält eine Prüfung Feld für Feld fest.</para>
/// <para><b>Dieselbe Liste beantwortet, wer etwas tun darf.</b> Was protokolliert wird, weil es
/// ein Recht ändert, verlangt auch die Stufe, die Rechte ändern darf — siehe
/// <see cref="IstRechteaenderung"/>. Zwei Listen liefen auseinander.</para>
/// </remarks>
internal static class Protokoll
{
    /// <summary>
    /// Die beobachteten Tabellen: ob die Zeile als solche ein Recht ist, und welche Felder.
    /// </summary>
    private static readonly Dictionary<Type, (bool ZeileIstRecht, string[] Felder)> Beobachtet = new()
    {
        // Dass es die Zeile gibt, ist das Recht. Anlegen und Löschen zählen darum für sich —
        // geschrieben werden trotzdem nur die genannten Felder, nie das Soll daneben.
        [typeof(AccountShare)] = (true,
            [nameof(AccountShare.AccountId), nameof(AccountShare.UserId), nameof(AccountShare.Level)]),
        [typeof(ModulePermission)] = (true,
            [nameof(ModulePermission.UserId), nameof(ModulePermission.Module), nameof(ModulePermission.Level)]),

        // Seit 08.12.2026, Stufe 5: dieselbe Aussage für die acht neuen Freigabelisten. Sie
        // stehen hier nicht der Vollständigkeit halber — dieselbe Liste sagt dem Wächter, dass
        // eine Freigabe zu vergeben Verwalten verlangt. Fehlte eine, trueg sich dort jeder ein,
        // der schreiben darf.
        [typeof(DocumentShare)] = (true,
            [nameof(DocumentShare.DocumentId), nameof(DocumentShare.UserId), nameof(DocumentShare.Level)]),
        [typeof(PolicyShare)] = (true,
            [nameof(PolicyShare.PolicyId), nameof(PolicyShare.UserId), nameof(PolicyShare.Level)]),
        [typeof(VehicleShare)] = (true,
            [nameof(VehicleShare.VehicleId), nameof(VehicleShare.UserId), nameof(VehicleShare.Level)]),
        [typeof(LoanShare)] = (true,
            [nameof(LoanShare.LoanId), nameof(LoanShare.UserId), nameof(LoanShare.Level)]),
        [typeof(DepotShare)] = (true,
            [nameof(DepotShare.DepotId), nameof(DepotShare.UserId), nameof(DepotShare.Level)]),
        [typeof(PurchaseShare)] = (true,
            [nameof(PurchaseShare.PurchaseId), nameof(PurchaseShare.UserId), nameof(PurchaseShare.Level)]),
        [typeof(EmploymentShare)] = (true,
            [nameof(EmploymentShare.EmploymentId), nameof(EmploymentShare.UserId), nameof(EmploymentShare.Level)]),
        [typeof(MedicalBillShare)] = (true,
            [nameof(MedicalBillShare.MedicalBillId), nameof(MedicalBillShare.UserId), nameof(MedicalBillShare.Level)]),

        // Keine Freigabe, sondern ein Eigentumsanteil: Prozent und eingebrachtes Eigenkapital,
        // und keine Stufe. Er steht trotzdem hier, und das soll so bleiben — wer ihn ändert,
        // verschiebt, wem das Objekt gehört, und dieselbe Liste verlangt dafür Verwalten statt
        // bloßem Schreiben. Ihn herauszunehmen, weil er oben nicht hingehört, wäre eine
        // Lockerung und keine Aufräumung.
        [typeof(PropertyShare)] = (true,
            [nameof(PropertyShare.PropertyId), nameof(PropertyShare.UserId)]),

        // Hier ist nur ein Teil der Zeile ein Recht. Ein Konto oder einen Beleg anzulegen und zu
        // löschen ist Alltag; seine Freigabe oder seinen Eigentümer umzustellen nicht.
        //
        // Die sieben darunter kamen am 08.12.2026 dazu, und das war eine Lücke: Stufe 5 gab
        // ihnen Eigentümer und Freigabestufe, diese Liste blieb bei Konto und Beleg stehen.
        // Zweierlei folgte daraus, beides unbemerkt — ein Vertrag wechselte den Eigentümer,
        // ohne dass eine Zeile davon blieb, und der Wächter verlangte dafür nur Schreibrecht
        // statt Verwalten. Aufgefallen ist es erst, als es eine Bedienung dafür geben sollte.
        [typeof(Account)] = (false, [nameof(Account.Sharing), nameof(Account.OwnerUserId)]),
        [typeof(Document)] = (false, [nameof(Document.Sharing), nameof(Document.OwnerUserId)]),
        [typeof(Policy)] = (false, [nameof(Policy.Sharing), nameof(Policy.OwnerUserId)]),
        [typeof(Vehicle)] = (false, [nameof(Vehicle.Sharing), nameof(Vehicle.OwnerUserId)]),
        [typeof(Loan)] = (false, [nameof(Loan.Sharing), nameof(Loan.OwnerUserId)]),
        [typeof(Depot)] = (false, [nameof(Depot.Sharing), nameof(Depot.OwnerUserId)]),
        [typeof(Purchase)] = (false, [nameof(Purchase.Sharing), nameof(Purchase.OwnerUserId)]),
        [typeof(Employment)] = (false, [nameof(Employment.Sharing), nameof(Employment.OwnerUserId)]),
        [typeof(MedicalBill)] = (false, [nameof(MedicalBill.Sharing), nameof(MedicalBill.OwnerUserId)]),
    };

    /// <summary>
    /// Die Tabellennamen in Worten.
    /// </summary>
    /// <remarks>
    /// <para><b>Sie steht hier, weil sie <see cref="Beobachtet"/> decken muss.</b> Was
    /// protokolliert wird, erscheint auf einem Schirm, und dort will niemand wissen, wie die
    /// Tabelle heißt. Stünde die Liste in einem Dienst, liefe sie von dieser hier weg; so
    /// liegen beide nebeneinander, und eine Prüfung hält sie gegeneinander.</para>
    /// <para><b>Sie beschriftet auch die Absagen des Wächters.</b> „Freigaben für Policy zu
    /// ändern ist dem Verwalten vorbehalten“ stand bis zum 08.12.2026 so da — der Wächter
    /// kannte nur Konto und Beleg und gab sonst den Klassennamen aus. Das fiel erst auf, als
    /// es für die sieben Sachen aus Stufe 5 eine Bedienung geben sollte, die genau diese
    /// Absage auslösen kann.</para>
    /// <para><b>Ein unbekannter Name bleibt stehen, wie er ist</b> — falsch raten wäre
    /// schlechter als roh anzeigen.</para>
    /// </remarks>
    public static readonly IReadOnlyDictionary<string, string> Namen =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [nameof(ModulePermission)] = "Modulrecht",

            // Jede Sache hat ihre eigene Freigabeliste — und darum trägt jede hier ihren Namen.
            [nameof(AccountShare)] = "Kontofreigabe",
            [nameof(DocumentShare)] = "Belegfreigabe",
            [nameof(PolicyShare)] = "Vertragsfreigabe",
            [nameof(VehicleShare)] = "Fahrzeugfreigabe",
            [nameof(LoanShare)] = "Darlehensfreigabe",
            [nameof(DepotShare)] = "Depotfreigabe",
            [nameof(PurchaseShare)] = "Anschaffungsfreigabe",
            [nameof(EmploymentShare)] = "Freigabe des Arbeitsverhältnisses",
            [nameof(MedicalBillShare)] = "Freigabe einer Arztrechnung",

            // Kein Freigabename: Der Objektanteil sagt, wem wie viel vom Objekt gehört —
            // nicht, wer es sehen darf. Bis zum 08.12.2026 hieß er „Objektfreigabe“ und stand
            // zwischen den Freigabelisten. Wer im Protokoll las, jemand habe eine
            // Objektfreigabe geändert, las etwas, das nie geschehen war.
            [nameof(PropertyShare)] = "Eigentumsanteil",

            [nameof(Account)] = "Konto",
            [nameof(Document)] = "Beleg",
            [nameof(Policy)] = "Vertrag",
            [nameof(Vehicle)] = "Fahrzeug",
            [nameof(Loan)] = "Darlehen",
            [nameof(Depot)] = "Depot",
            [nameof(Purchase)] = "Anschaffung",
            [nameof(Employment)] = "Arbeitsverhältnis",
            [nameof(MedicalBill)] = "Arztrechnung",
        };

    /// <summary>Der Tabellenname in Worten — oder roh, wenn er nicht in der Liste steht.</summary>
    /// <remarks>
    /// Gefragt wird mit dem Namen und nicht mit dem Typ, weil das Protokoll in der Datenbank
    /// nur den Namen führt: Eine gelöschte Klasse hinterlässt dort Zeilen, die weiter lesbar
    /// bleiben sollen.
    /// </remarks>
    public static string Benennen(string subjekt)
        => Namen.TryGetValue(subjekt, out var name) ? name : subjekt;

    /// <summary>Die Tabellen, bei denen schon das Anlegen und Löschen ein Recht ändert.</summary>
    public static IReadOnlyCollection<Type> GanzeZeile
        => [.. Beobachtet.Where(x => x.Value.ZeileIstRecht).Select(x => x.Key)];

    /// <summary>
    /// Je beobachteter Tabelle die Felder, die ins Protokoll geschrieben werden — und nur die.
    /// </summary>
    public static IReadOnlyDictionary<Type, string[]> Protokollierte
        => Beobachtet.ToDictionary(x => x.Key, x => x.Value.Felder);

    /// <summary>
    /// Ob diese Änderung eine Rechteänderung ist — dann verlangt sie <c>Manage</c>, nicht <c>Write</c>.
    /// </summary>
    /// <remarks>
    /// Dieselbe Liste beantwortet beide Fragen, und das ist Absicht: Was protokolliert wird,
    /// weil es ein Recht ändert, verlangt auch die Stufe, die Rechte ändern darf. Zwei Listen
    /// liefen früher oder später auseinander, und dann stünde etwas im Protokoll, das niemand
    /// hätte tun dürfen — oder umgekehrt. Umgekehrt gilt es genauso: Wer am monatlichen Soll
    /// einer Freigabe etwas ändert, ändert kein Recht und braucht dafür auch keines.
    /// </remarks>
    public static bool IstRechteaenderung(EntityEntry eintrag)
    {
        if (!Beobachtet.TryGetValue(eintrag.Metadata.ClrType, out var was))
        {
            return false;
        }

        return eintrag.State switch
        {
            EntityState.Added or EntityState.Deleted => was.ZeileIstRecht,
            EntityState.Modified => Betroffene(eintrag, was.Felder).Count > 0,
            _ => false,
        };
    }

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
        if (!Beobachtet.TryGetValue(eintrag.Metadata.ClrType, out var was))
        {
            return null;
        }

        var (aktion, detail) = eintrag.State switch
        {
            EntityState.Added when was.ZeileIstRecht
                => (AuditAction.Created, Genannte(eintrag, was.Felder, alteWerte: false)),
            EntityState.Deleted when was.ZeileIstRecht
                => (AuditAction.Removed, Genannte(eintrag, was.Felder, alteWerte: true)),
            EntityState.Modified
                => (AuditAction.Changed, Geaenderte(eintrag, was.Felder)),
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

            // Die 0 steht im Kontext für „niemand angemeldet“ — Einrichtung, Wanderung,
            // Hintergrunddienst. Daraus einen Benutzer Nummer 0 zu machen wäre eine Erfindung.
            ActorUserId = handelnder is > 0 ? handelnder : null,
            Action = aktion,
            Subject = eintrag.Metadata.ClrType.Name,
            SubjectId = eintrag.Properties.FirstOrDefault(p => p.Metadata.Name == "Id")
                ?.CurrentValue as int? ?? 0,
            Detail = detail,
        };
    }

    /// <summary>Die genannten Felder einer Zeile — und keines daneben.</summary>
    private static string Genannte(EntityEntry eintrag, string[] felder, bool alteWerte)
        => string.Join(", ", eintrag.Properties
            .Where(p => felder.Contains(p.Metadata.Name))
            .Select(p => $"{p.Metadata.Name}: {Zeigen(alteWerte ? p.OriginalValue : p.CurrentValue)}"));

    /// <summary>
    /// Die geänderten der genannten Felder mit altem und neuem Wert — oder <c>null</c>, wenn
    /// keines von ihnen angefasst wurde.
    /// </summary>
    private static string? Geaenderte(EntityEntry eintrag, string[] felder)
    {
        var betroffen = Betroffene(eintrag, felder)
            .Select(p => $"{p.Metadata.Name}: {Zeigen(p.OriginalValue)} → {Zeigen(p.CurrentValue)}")
            .ToList();

        return betroffen.Count == 0 ? null : string.Join(", ", betroffen);
    }

    private static List<PropertyEntry> Betroffene(EntityEntry eintrag, string[] felder)
        => [.. eintrag.Properties.Where(p => p.IsModified && felder.Contains(p.Metadata.Name))];

    private static string Zeigen(object? wert) => wert switch
    {
        null => "(leer)",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => wert.ToString() ?? "(leer)",
    };
}
