using FinanzApp.Shared.Contracts;

namespace FinanzApp.Shared.Formatting;

/// <summary>
/// Welchen Bereich ein Objekt nahelegt, an dem ein Beleg hängt.
/// </summary>
/// <remarks>
/// <para>Seit dem 02.01.2027 bringt die Belegart den Bereich nicht mehr mit: Eine Kündigung
/// ist eine Kündigung, gleich ob sie zur Versicherung oder zur Wohnung gehört. Für die
/// Arten, die nur die Form des Blattes nennen, fehlt damit jeder Vorschlag — und der Beleg
/// lässt sich nicht ablegen, bis jemand einen Bereich antippt.</para>
/// <para>Das Objekt weiß es oft besser als die Art. Eine Police <em>ist</em> Versicherung,
/// ein Arbeitgeber <em>ist</em> Arbeit; das steht nicht in einer Statistik, sondern in der
/// Sache selbst. Genau diese Zuordnungen stehen hier und keine weiteren.</para>
/// <para><b>Warum nicht gemessen.</b> Es lag nahe, die Zuordnung aus dem eigenen Bestand zu
/// rechnen — welcher Bereich liegt hinter den Belegen an Darlehen, an Fahrzeugen, an
/// Verträgen? Diese Messung taugt nichts, und zwar grundsätzlich: Bis zum selben Tag
/// <em>erbte</em> jeder Beleg seinen Bereich von seiner Art. Der Bestand zeigt also,
/// welche Arten an welchen Objekten hängen, und nicht, wohin die Belege gehören. Eine
/// Zahl daraus bestätigte nur die Regel, die wir gerade abgeschafft haben.</para>
/// <para><b>Was fehlt, fehlt mit Absicht.</b> Darlehen, Vertrag, Buchung, Rechnung,
/// Anschaffung und Beleg sagen den Bereich nicht: Ein Darlehen kann am Haus hängen oder am
/// Wagen, ein Vertrag an beidem. Dort bleibt es beim leeren Feld und beim Antippen — ein
/// falscher Vorschlag, der wie eine Wahl aussieht, kostet mehr als ein fehlender.</para>
/// </remarks>
public static class TargetAreas
{
    /// <summary>Der Bereich, den dieses Objekt nahelegt — oder keiner.</summary>
    public static DocumentArea? For(LinkTargetType? ziel) => ziel switch
    {
        LinkTargetType.Policy or LinkTargetType.LifeInsurance => DocumentArea.Insurance,
        LinkTargetType.MedicalBill => DocumentArea.Health,
        LinkTargetType.Employer
            or LinkTargetType.EmploymentContract
            or LinkTargetType.Payslip => DocumentArea.Work,
        LinkTargetType.Account or LinkTargetType.Portfolio => DocumentArea.Finance,
        LinkTargetType.Property or LinkTargetType.BuildingComponent => DocumentArea.Housing,
        LinkTargetType.Vehicle => DocumentArea.Vehicle,
        _ => null,
    };
}
