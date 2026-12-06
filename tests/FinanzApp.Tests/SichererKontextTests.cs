namespace FinanzApp.Tests;

/// <summary>
/// Was die Startseite tut, muss auch über schlichtes http gehen.
/// </summary>
/// <remarks>
/// <para>Der Browser gibt einige Fähigkeiten nur in einem „sicheren Kontext“ frei: über
/// <c>https</c>, oder auf <c>localhost</c>. Im Heimbetrieb läuft die Anwendung über
/// schlichtes <c>http</c> im eigenen Netz (siehe <c>Betrieb:AllowInsecureHttp</c>) — dann
/// sind diese Fähigkeiten nicht etwa gesperrt, sondern schlicht <c>undefined</c>.</para>
/// <para>Genau daran hing ein Fehler bei jedem Seitenaufruf:
/// <c>navigator.serviceWorker.register(…)</c> stand ungeschützt da, und
/// <c>navigator.serviceWorker</c> gibt es dort nicht. Beim Entwickeln fiel es nie auf, weil
/// <c>localhost</c> als sicher gilt — dieselbe Falle wie bei den Sitzungs-Cookies, siehe
/// <see cref="SessionCookieTests"/>.</para>
/// </remarks>
public sealed class SichererKontextTests
{
    /// <summary>
    /// Die Registrierung steht hinter einer Abfrage.
    /// </summary>
    [Fact]
    public void Der_Service_Worker_wird_nur_angemeldet_wenn_es_ihn_gibt()
        => Assert.True(IstAbgesichert(Startseite()),
            "In index.html wird der Service Worker ohne Abfrage angemeldet. Ueber schlichtes "
            + "http im Netz gibt es navigator.serviceWorker nicht, und jeder Seitenaufruf "
            + "wirft dann einen Fehler. Auf localhost faellt das nie auf.");

    /// <summary>
    /// Die Prüfung erkennt den Fehler, den sie bewacht.
    /// </summary>
    /// <remarks>
    /// Ohne diese Eichung wüsste niemand, ob die Suche oben überhaupt etwas findet oder nur
    /// jede Datei durchwinkt.
    /// </remarks>
    [Theory]
    [InlineData("<script>navigator.serviceWorker.register('service-worker.js');</script>", false)]
    [InlineData("<script>if ('serviceWorker' in navigator) { navigator.serviceWorker.register('x'); }</script>", true)]

    // Wer gar keinen Service Worker anmeldet, kann auch nichts falsch machen.
    [InlineData("<script>console.log('nichts dergleichen');</script>", true)]
    public void Eine_ungeschuetzte_Anmeldung_faellt_auf(string html, bool erwartetHeil)
        => Assert.Equal(erwartetHeil, IstAbgesichert(html));

    /// <summary>
    /// Wer <c>serviceWorker.register</c> aufruft, muss vorher gefragt haben, ob es ihn gibt.
    /// </summary>
    private static bool IstAbgesichert(string html)
        => !html.Contains("serviceWorker.register")
           || html.Contains("'serviceWorker' in navigator");

    private static string Startseite()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Startseite", "index.html"));
}
