using FinanzApp.Api.Infrastructure;

namespace FinanzApp.Tests;

/// <summary>
/// Der Einmalcode, geprüft gegen die Testwerte der RFC selbst.
/// </summary>
/// <remarks>
/// <para><b>Warum fremde Testwerte und nicht eigene.</b> Eine Prüfung, die den erwarteten Wert
/// aus derselben Rechnung holt, die sie prüft, sagt nur, dass die Rechnung sich nicht ändert.
/// Sie bliebe grün, während kein Telefon der Welt denselben Code zeigt — und das fiele erst
/// auf, wenn jemand sich aussperrt.</para>
/// <para>RFC 6238 nennt in Anhang B eine Tabelle: dieses Geheimnis, dieser Zeitpunkt, dieser
/// Code. Diese Zahlen sind hier abgeschrieben.</para>
/// </remarks>
public sealed class EinmalcodeTests
{
    /// <summary>
    /// Das Geheimnis der RFC: die ASCII-Zeichen „12345678901234567890“, in Base32.
    /// </summary>
    private const string RfcSecret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    /// <summary>
    /// Die Tabelle aus RFC 6238, Anhang B — der SHA-1-Teil.
    /// </summary>
    /// <remarks>
    /// Die RFC zeigt acht Stellen; sechsstellige Apps nehmen davon die letzten sechs. Genau so
    /// steht es hier, und genau so rechnet die Anwendung.
    /// </remarks>
    [Theory]
    [InlineData(59L, "287082")]           // RFC: 94287082
    [InlineData(1111111109L, "081804")]   // RFC: 07081804
    [InlineData(1111111111L, "050471")]   // RFC: 14050471
    [InlineData(1234567890L, "005924")]   // RFC: 89005924
    [InlineData(2000000000L, "279037")]   // RFC: 69279037
    [InlineData(20000000000L, "353130")]  // RFC: 65353130
    public void Die_Testwerte_der_RFC_stimmen(long unixSekunden, string erwartet)
    {
        var moment = DateTimeOffset.FromUnixTimeSeconds(unixSekunden);

        Assert.Equal(erwartet, TimeBasedCode.Generate(RfcSecret, moment));
    }

    /// <summary>
    /// Ein Code vom letzten und vom nächsten Schritt gilt auch.
    /// </summary>
    /// <remarks>
    /// Ohne diesen Spielraum scheitert jeder, dessen Telefonuhr ein paar Sekunden abweicht
    /// oder der den Code im letzten Moment abtippt.
    /// </remarks>
    [Theory]
    [InlineData(-30)]
    [InlineData(0)]
    [InlineData(30)]
    public void Ein_Code_aus_dem_Spielraum_gilt(int versatzSekunden)
    {
        var jetzt = DateTimeOffset.FromUnixTimeSeconds(1111111111L);
        var code = TimeBasedCode.Generate(RfcSecret, jetzt.AddSeconds(versatzSekunden));

        Assert.True(TimeBasedCode.Verify(RfcSecret, code, jetzt));
    }

    /// <summary>
    /// Was weiter zurück oder voraus liegt, gilt nicht mehr.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zum Spielraum: Ein <c>Verify</c>, das immer wahr sagt, bestünde die
    /// vorige Prüfung genauso.
    /// </remarks>
    [Theory]
    [InlineData(-90)]
    [InlineData(90)]
    public void Ausserhalb_des_Spielraums_gilt_nichts(int versatzSekunden)
    {
        var jetzt = DateTimeOffset.FromUnixTimeSeconds(1111111111L);
        var code = TimeBasedCode.Generate(RfcSecret, jetzt.AddSeconds(versatzSekunden));

        Assert.False(TimeBasedCode.Verify(RfcSecret, code, jetzt));
    }

    /// <summary>
    /// Ein Code aus einem anderen Geheimnis gilt nicht.
    /// </summary>
    [Fact]
    public void Ein_fremdes_Geheimnis_passt_nicht()
    {
        var jetzt = DateTimeOffset.FromUnixTimeSeconds(1111111111L);
        var fremd = TimeBasedCode.Generate(TimeBasedCode.NewSecret(), jetzt);

        Assert.False(TimeBasedCode.Verify(RfcSecret, fremd, jetzt));
    }

    /// <summary>
    /// Leerzeichen im getippten Code stören nicht.
    /// </summary>
    /// <remarks>
    /// Manche Apps zeigen „123 456“. Wer das abtippt, meint denselben Code.
    /// </remarks>
    [Fact]
    public void Leerzeichen_im_getippten_Code_stoeren_nicht()
    {
        var jetzt = DateTimeOffset.FromUnixTimeSeconds(1111111111L);
        var code = TimeBasedCode.Generate(RfcSecret, jetzt);
        var getippt = code[..3] + " " + code[3..];

        Assert.True(TimeBasedCode.Verify(RfcSecret, getippt, jetzt));
    }

    /// <summary>
    /// Unfug wird abgewiesen, nicht geworfen.
    /// </summary>
    /// <remarks>
    /// Was aus einem Eingabefeld kommt, darf die Anmeldung nicht zum Absturz bringen — auch
    /// nicht ein Geheimnis, das in der Datenbank verdorben ist.
    /// </remarks>
    [Theory]
    [InlineData(RfcSecret, "")]
    [InlineData(RfcSecret, "abcdef")]
    [InlineData(RfcSecret, "12345")]
    [InlineData(RfcSecret, "1234567")]
    [InlineData("", "123456")]
    [InlineData("kein base32: 189!", "123456")]
    public void Unfug_wird_abgewiesen(string geheimnis, string code)
        => Assert.False(TimeBasedCode.Verify(geheimnis, code, DateTimeOffset.UnixEpoch));

    /// <summary>
    /// Ein frisches Geheimnis ist lang genug und wirklich neu.
    /// </summary>
    [Fact]
    public void Ein_frisches_Geheimnis_ist_lang_genug_und_neu()
    {
        var eins = TimeBasedCode.NewSecret();
        var zwei = TimeBasedCode.NewSecret();

        Assert.Equal(32, eins.Length);
        Assert.NotEqual(eins, zwei);
        Assert.All(eins, z => Assert.Contains(z, "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"));
    }

    /// <summary>
    /// Die Adresse für die App trägt alles, was sie braucht.
    /// </summary>
    /// <remarks>
    /// Der Herausgeber steht zweimal darin, im Pfad und als Parameter. Ältere Apps lesen das
    /// eine, neuere das andere; wer es weglässt, bekommt einen Eintrag ohne Namen.
    /// </remarks>
    [Fact]
    public void Die_Adresse_traegt_was_die_App_braucht()
    {
        var uri = TimeBasedCode.Uri(RfcSecret, "FinanzApp", "wer@example.de");

        Assert.StartsWith("otpauth://totp/FinanzApp:wer%40example.de?", uri);
        Assert.Contains($"secret={RfcSecret}", uri);
        Assert.Contains("issuer=FinanzApp", uri);
        Assert.Contains("digits=6", uri);
        Assert.Contains("period=30", uri);
    }

    /// <summary>
    /// Zum Abtippen steht das Geheimnis in Vierergruppen.
    /// </summary>
    [Fact]
    public void Zum_Abtippen_steht_es_in_Gruppen()
    {
        var lesbar = TimeBasedCode.Readable(RfcSecret);

        Assert.Equal("GEZD GNBV GY3T QOJQ GEZD GNBV GY3T QOJQ", lesbar);

        // Und was so dasteht, muss auch wieder gelten: Wer es abtippt, tippt die Leerzeichen
        // mit, und ein Verify, das daran scheitert, hilft niemandem.
        var jetzt = DateTimeOffset.FromUnixTimeSeconds(1111111111L);
        var code = TimeBasedCode.Generate(RfcSecret, jetzt);

        Assert.True(TimeBasedCode.Verify(lesbar, code, jetzt));
    }
}
