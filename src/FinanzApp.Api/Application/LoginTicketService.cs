using System.Globalization;
using Microsoft.AspNetCore.DataProtection;

namespace FinanzApp.Api.Application;

/// <summary>
/// Der Zwischenschein zwischen Kennwort und zweitem Faktor.
/// </summary>
/// <remarks>
/// <para><b>Warum überhaupt etwas dazwischen.</b> Zwischen „das Kennwort stimmt" und
/// „angemeldet" liegt bei einem zweiten Faktor ein Schritt, und irgendwo muss stehen, wer
/// gerade dabei ist. Eine halb angemeldete Sitzung wäre der gefährlichere Weg: Sie liegt in
/// derselben Tabelle wie die echten und könnte an irgendeiner Stelle als vollwertig
/// durchgehen.</para>
/// <para><b>Verschlüsselt statt gespeichert.</b> Der Schein trägt die Benutzernummer und den
/// Zeitpunkt in sich, geschützt mit dem Schlüssel, mit dem die Anwendung auch ihre
/// Anmelde-Cookies schützt. Wer ihn fälschen will, braucht denselben Schlüssel — und eine
/// Tabelle, die bei jedem Anmeldeversuch eine Zeile bekäme und niemand aufräumt, gibt es
/// nicht.</para>
/// <para><b>Fünf Minuten.</b> Lang genug, um das Telefon zu suchen; kurz genug, dass ein
/// abgefangener Schein nichts mehr wert ist, bis jemand ihn benutzen könnte. Er allein
/// genügt ohnehin nicht — ohne Code öffnet er nichts.</para>
/// </remarks>
public sealed class LoginTicketService(IDataProtectionProvider provider)
{
    /// <summary>Wie lange ein Schein gilt.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly ITimeLimitedDataProtector schutz =
        provider.CreateProtector("FinanzApp.Anmeldung.ZweiterFaktor").ToTimeLimitedDataProtector();

    /// <summary>Stellt einen Schein für diesen Benutzer aus.</summary>
    public string Issue(int userId)
        => schutz.Protect(userId.ToString(CultureInfo.InvariantCulture), Lifetime);

    /// <summary>
    /// Liest die Benutzernummer aus einem Schein, oder <c>null</c>.
    /// </summary>
    /// <remarks>
    /// Abgelaufen, verfälscht oder aus einer anderen Anwendung: alles drei gibt <c>null</c>.
    /// Der Unterschied gehört nicht in die Antwort — er sagte einem Fremden, ob er auf dem
    /// richtigen Weg ist.
    /// </remarks>
    public int? Read(string? ticket)
    {
        if (ticket is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            return int.TryParse(
                schutz.Unprotect(ticket), NumberStyles.Integer, CultureInfo.InvariantCulture,
                out var id)
                ? id
                : null;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }
}
