using FinanzApp.Api.Infrastructure;
using Microsoft.AspNetCore.Http;

namespace FinanzApp.Tests;

/// <summary>
/// Wann das Sitzungs-Cookie eine verschlüsselte Verbindung verlangt.
/// </summary>
/// <remarks>
/// <para>Der Vermerk „secure“ am Cookie ist keine Empfehlung: Der Browser nimmt das Cookie an
/// und schickt es über <c>http://</c> trotzdem nie zurück. Von einem anderen Gerät aus sieht
/// das aus wie eine Anmeldung, die nicht greift — Kennwort richtig, und die Anmeldeseite steht
/// wieder da. Niemand bekommt dabei einen Fehler zu sehen, denn aus Sicht des Servers war
/// einfach niemand angemeldet.</para>
/// <para>Deshalb steht die Regel an einer Stelle, die sich prüfen lässt, statt als Bedingung
/// mitten in der Einrichtung der Anmeldung. Was hier nicht steht, ist die Frage, ob
/// <c>Program.cs</c> sie auch benutzt — das zeigt erst eine Anmeldung von einem zweiten Gerät.
/// </para>
/// </remarks>
public sealed class SessionCookieTests
{
    /// <summary>
    /// Im Betrieb verlangt das Cookie eine verschlüsselte Verbindung.
    /// </summary>
    /// <remarks>
    /// Der Normalfall und die Voreinstellung. Wer nichts einstellt, bekommt den Schutz.
    /// </remarks>
    [Fact]
    public void Im_Betrieb_verlangt_das_Cookie_Verschluesselung()
    {
        Assert.Equal(
            CookieSecurePolicy.Always,
            OperationOptions.SessionCookiePolicy(isDevelopment: false, allowInsecureHttp: false));
    }

    /// <summary>
    /// Der Schalter nimmt die Forderung zurück — und nur er.
    /// </summary>
    /// <remarks>
    /// <para><b>SameAsRequest und nicht None.</b> Über https bleibt der Vermerk gesetzt. Sonst
    /// verlöre eine spätere Aufstellung hinter einem Reverse Proxy den Schutz, ohne dass
    /// jemand etwas geändert hätte: Der Schalter bliebe stehen, weil er einmal gebraucht
    /// wurde, und niemand sähe, dass er seither etwas anderes bedeutet.</para>
    /// </remarks>
    [Fact]
    public void Der_Schalter_laesst_http_zu_und_haelt_https_geschuetzt()
    {
        Assert.Equal(
            CookieSecurePolicy.SameAsRequest,
            OperationOptions.SessionCookiePolicy(isDevelopment: false, allowInsecureHttp: true));
    }

    /// <summary>
    /// In der Entwicklung gilt dieselbe Lockerung, ohne dass jemand sie einträgt.
    /// </summary>
    /// <remarks>
    /// Das Entwicklungsprofil der API ist <c>http://localhost:5111</c>. Ohne diese Zeile wäre
    /// die Anwendung auf dem eigenen Rechner nicht zu bedienen.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void In_der_Entwicklung_reicht_http(bool allowInsecureHttp)
    {
        Assert.Equal(
            CookieSecurePolicy.SameAsRequest,
            OperationOptions.SessionCookiePolicy(isDevelopment: true, allowInsecureHttp));
    }

    /// <summary>
    /// Ohne Eintrag ist der Schalter aus.
    /// </summary>
    /// <remarks>
    /// Eine Lockerung, die man bekommt, ohne sie zu wollen, ist keine Entscheidung. Die
    /// Voreinstellung gehört deshalb zur Regel und nicht zur Konfigurationsdatei — eine Datei
    /// kann fehlen.
    /// </remarks>
    [Fact]
    public void Ohne_Eintrag_bleibt_der_Schalter_aus()
    {
        Assert.False(new OperationOptions().AllowInsecureHttp);
    }

    /// <summary>
    /// Ohne Eintrag bleibt der Schlüsselbund, wo das Rahmenwerk ihn hinlegt.
    /// </summary>
    /// <remarks>
    /// Der Umzug des Bundes ist eine Antwort auf den Container und sonst auf nichts. Auf
    /// dem eigenen Rechner liegt er im Benutzerprofil, überlebt dort jeden Neustart und
    /// soll genau deshalb nicht angefasst werden: Ein verlegter Bund meldete alle ab, und
    /// niemand suchte den Grund in einer Einstellung, die er nie gesetzt hat.
    /// </remarks>
    [Fact]
    public void Ohne_Eintrag_bleibt_der_Schluesselbund_wo_er_ist()
    {
        Assert.Equal(string.Empty, new OperationOptions().DataProtectionRoot);
    }
}
