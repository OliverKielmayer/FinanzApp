using Microsoft.AspNetCore.Http;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Was für diese Aufstellung gilt und nicht für die Anwendung.
/// </summary>
/// <remarks>
/// Hier steht, was der Rechner mitbringt, auf dem die Anwendung läuft — nicht, was der
/// Haushalt davon hält. Fachliches gehört in die Datenbank und nicht in eine Datei, die bei
/// jedem anders aussieht.
/// </remarks>
public sealed class OperationOptions
{
    public const string SectionName = "Betrieb";

    /// <summary>Wie diese Aufstellung heißt, wenn sie nicht der Betrieb ist.</summary>
    /// <remarks>
    /// <para>Leer im Betrieb, und dann steht nirgends etwas. Ein Band, das immer da ist,
    /// liest niemand mehr — dieselbe Regel wie beim Verbindungsband.</para>
    /// <para>Gesetzt im Labor. Seit es zwei Aufstellungen gibt, die dieselbe Anwendung
    /// zeigen und sich nur im Port unterscheiden, ist „voneinander zu unterscheiden"
    /// keine Bequemlichkeit mehr: Wer im Labor etwas löscht, meint das Labor.</para>
    /// </remarks>
    public string InstanceLabel { get; set; } = string.Empty;

    /// <summary>
    /// Lässt die Anmeldung auch über eine unverschlüsselte Verbindung zu.
    /// </summary>
    /// <remarks>
    /// <para><b>Aus, und zwar mit Absicht.</b> Sonst trägt das Sitzungs-Cookie den Vermerk „nur
    /// über verschlüsselte Verbindungen“. Der Browser nimmt es dann zwar an, schickt es über
    /// <c>http://</c> aber nie zurück — von einem anderen Gerät aus sieht das aus wie ein
    /// falsches Kennwort, das keines ist: Anmeldung abgeschickt, und die Anmeldeseite steht
    /// wieder da. Ohne Fehlermeldung, denn aus Sicht des Servers war einfach niemand da.
    /// Denselben Weg geht der Ordnerdienst, der seine Sitzung in einem
    /// <c>CookieContainer</c> hält; auch er käme nicht über die Anmeldung hinaus.</para>
    /// <para><b>Eingeschaltet läuft das Cookie ungeschützt über die Leitung,</b> und wer es
    /// mitliest, ist angemeldet. Vertretbar ist das dort, wo die Leitung selbst geschützt ist
    /// — ein WireGuard-Tunnel ins eigene Heimnetz — und wo niemand Fremdes an diesem Netz
    /// hängt. In einem Betrieb, einem fremden WLAN oder gleich im Internet ist es das nicht.
    /// Deshalb ein eigener Schalter und keine Ableitung aus der Umgebung: Wer ihn umlegt, hat
    /// es entschieden und nicht übersehen.</para>
    /// <para><b>Was der Schalter nicht zurückholt.</b> Browser sperren über <c>http://</c>
    /// mehr als nur das Cookie: Der Service Worker meldet sich nicht an, damit gibt es die
    /// Anwendung nicht als Symbol auf dem Startbildschirm und nicht ohne Netz. Und die Kamera
    /// in der Seite bleibt zu — <c>getUserMedia</c> gibt es nur im gesicherten Kontext. Ein
    /// Beleg lässt sich am Telefon weiterhin fotografieren, nur über den Dateiwähler und die
    /// Kamera-App des Geräts statt über die Vorschau in der Seite.</para>
    /// </remarks>
    public bool AllowInsecureHttp { get; set; }

    /// <summary>
    /// Wo der Schlüsselbund liegt, mit dem das Sitzungs-Cookie verschlüsselt wird.
    /// </summary>
    /// <remarks>
    /// <para>Leer heißt: dort, wo das Rahmenwerk ihn von sich aus ablegt — im Profil des
    /// Benutzers. Auf dem eigenen Rechner ist das richtig, und dort ändert sich nichts.</para>
    /// <para><b>In einem Container ist dieser Ort eine Falle.</b> Er liegt im Dateisystem des
    /// Containers, und das ist nach jedem Neubau ein anderes. Der Bund wäre weg, und mit ihm
    /// die Gültigkeit jedes ausgegebenen Cookies: Alle Angemeldeten stünden wieder vor der
    /// Anmeldung, ohne dass jemand etwas geändert hätte. Ein Fehler, der wie ein Zufall
    /// aussieht — er trifft genau die, die gerade eine neue Fassung aufgespielt haben.</para>
    /// <para>Der Bund gehört deshalb dorthin, wo auch die Daten liegen. Verschlüsselt ist er
    /// dabei nicht: Unter Windows übernimmt das DPAPI, unter Linux gibt es nichts
    /// Entsprechendes. Wer den Ordner lesen kann, liest ohnehin die Belege und die
    /// Datenbank — der Schlüssel ist dort die kleinste Sorge.</para>
    /// </remarks>
    public string DataProtectionRoot { get; set; } = string.Empty;

    /// <summary>
    /// Die Regel für das Sitzungs-Cookie.
    /// </summary>
    /// <remarks>
    /// <c>SameAsRequest</c> und nicht <c>None</c>: Über https bleibt der Vermerk gesetzt. Der
    /// Schalter erlaubt die unverschlüsselte Verbindung, er verbietet nicht die verschlüsselte
    /// — sonst verlöre eine spätere Aufstellung hinter einem Reverse Proxy den Schutz, ohne
    /// dass jemand etwas geändert hätte.
    /// </remarks>
    public static CookieSecurePolicy SessionCookiePolicy(bool isDevelopment, bool allowInsecureHttp)
        => isDevelopment || allowInsecureHttp
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
}
