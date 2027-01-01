using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Endpoints;
using FinanzApp.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContext<FinanzAppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("FinanzApp")
                      ?? "Data Source=finanzapp.db"));

// Enums gehen als Name über die Leitung. Das hält die JSON-Antworten lesbar und entkoppelt
// den Client von der numerischen Reihenfolge.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Die Beispieldaten hängen an einem festen Stichtag, damit Monatssummen und Budgets stimmig
// bleiben. Ohne "Demo:Today" läuft die Anwendung auf der echten Uhr.
var demoToday = builder.Configuration["Demo:Today"];
if (DateTime.TryParse(demoToday, out var fixedToday))
{
    builder.Services.AddSingleton<IClock>(new FixedClock(fixedToday));
}
else
{
    // Vollständig qualifiziert: Microsoft.AspNetCore.Authentication bringt einen gleichnamigen Typ mit.
    builder.Services.AddSingleton<IClock, FinanzApp.Api.Infrastructure.SystemClock>();
}

// ── Anmeldung ──────────────────────────────────────────────────────────────────────────────
//
// Cookie statt Token: Client und API teilen sich einen Ursprung, damit ist das Cookie die
// einfachere und sicherere Wahl — es liegt httpOnly im Browser und ist für Skripte unerreichbar.
builder.Services.AddHttpContextAccessor();

// Was diese Aufstellung mitbringt. Vor der Anmeldung gelesen, weil die erste Frage daran
// hängt: ob das Sitzungs-Cookie eine verschlüsselte Verbindung verlangen darf.
var betrieb = builder.Configuration.GetSection(OperationOptions.SectionName)
                  .Get<OperationOptions>() ?? new OperationOptions();
builder.Services.AddSingleton(betrieb);

// Der Schlüsselbund hinter dem Sitzungs-Cookie. Ohne Angabe bleibt es beim Ort des
// Rahmenwerks; warum das in einem Container der falsche ist, steht in OperationOptions.
if (betrieb.DataProtectionRoot is { Length: > 0 } schluesselbund)
{
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(Directory.CreateDirectory(schluesselbund));
}

// Echte Uhr für alles, was Gültigkeit bestimmt — der Demo-Stichtag gilt nur fachlich.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "finanzapp.session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = OperationOptions.SessionCookiePolicy(
            builder.Environment.IsDevelopment(), betrieb.AllowInsecureHttp);
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = true;

        // Diese Anwendung ist eine API: ein nicht angemeldeter Aufruf bekommt 401 und nicht
        // eine Weiterleitung auf eine Anmeldeseite, die es serverseitig gar nicht gibt.
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };

        // Das Cookie allein reicht nicht: bei jeder Anfrage wird geprüft, ob die Sitzung noch
        // gilt. Nur so lässt sich „Angemeldet bleiben“ überhaupt widerrufen.
        options.Events.OnValidatePrincipal = async context =>
        {
            // Die Sitzungs-Id kommt aus dem gerade entschlüsselten Cookie. HttpContext.User ist
            // an dieser Stelle noch nicht gesetzt — CurrentUser läse hier ins Leere.
            var claim = context.Principal?.FindFirst(AppClaims.SessionId)?.Value;
            var auth = context.HttpContext.RequestServices.GetRequiredService<AuthService>();

            if (!Guid.TryParse(claim, out var sessionId) || await auth.TouchSessionAsync(sessionId) is null)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });

builder.Services.AddAppAuthorization();

// Bremst das Durchprobieren von Zugangsdaten, bevor die Kontosperre überhaupt greift.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unbekannt",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,
            Window = TimeSpan.FromMinutes(1),
        }));
});

// ── Mailversand ────────────────────────────────────────────────────────────────────────────
var mailOptions = builder.Configuration.GetSection(MailOptions.SectionName).Get<MailOptions>() ?? new MailOptions();
builder.Services.AddSingleton(mailOptions);
if (mailOptions.IsConfigured)
{
    builder.Services.AddSingleton<IMailSender, SmtpMailSender>();
}
else
{
    // Ohne diese Zeile ist „es kommt keine Mail an“ beim Start nicht zu sehen, sondern erst,
    // wenn jemand vergeblich auf eine wartet.
    Console.WriteLine(string.IsNullOrWhiteSpace(mailOptions.Host)
        ? "Mail: kein Postausgang (Mail:Host leer). Reset-Links stehen im Protokoll."
        : $"Mail: {mailOptions.Host} vorbereitet, aber Mail:Password fehlt. "
          + "Reset-Links stehen im Protokoll.");

    builder.Services.AddSingleton<IMailSender, LoggingMailSender>();
}

// Auszugsdateien. Der Zwischenspeicher haelt die gelesene Datei zwischen Vorschau und
// Uebernahme — begrenzt, damit ein Stapel Uploads den Server nicht auffuellt.
builder.Services.AddMemoryCache(options => options.SizeLimit = 50_000);
builder.Services.AddSingleton<IStatementParser, CamtStatementParser>();

builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<TwoFactorService>();

// Der Zwischenschein haelt keinen Zustand und darf einer fuer alle sein.
builder.Services.AddSingleton<LoginTicketService>();
builder.Services.AddScoped<HouseholdService>();
builder.Services.AddScoped<PermissionService>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<FreigabeService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<TransactionService>();
builder.Services.AddScoped<BudgetService>();
builder.Services.AddScoped<PortfolioService>();
builder.Services.AddScoped<LoanService>();
builder.Services.AddScoped<ImportService>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<OverviewService>();
builder.Services.AddScoped<DashboardService>();

// ── Erweiterung: Dokumente, Vorgänge, Gesundheit, Versicherungen, Wohnen, Liquidität ───────
var documentOptions = builder.Configuration.GetSection(DocumentStorageOptions.SectionName)
                          .Get<DocumentStorageOptions>() ?? new DocumentStorageOptions();
builder.Services.AddSingleton(documentOptions);
builder.Services.AddSingleton<DocumentPathService>();

// Ohne angebundene Texterkennung bleibt die Erfassungsmaske leer — der Flow läuft trotzdem.
builder.Services.AddSingleton<IBillTextExtractor, ReadingBillTextExtractor>();

// Dasselbe Prinzip für Policen: eine Schnittstelle, austauschbar, und ohne sie läuft der
// Anlege-Flow trotzdem — nur mit leerer Maske.
builder.Services.AddSingleton<IPolicyDocumentAnalyzer, NoPolicyDocumentAnalyzer>();

// Das Sprachmodell, das Schreiben daraufhin durchsieht, ob sie etwas verlangen. Dieselbe
// Bauart wie die Texterkennung: eine Schnittstelle, abschaltbar, standardmäßig aus. Ohne
// eingerichtetes Modell findet die Anwendung, was die Leseregeln finden, und sagt das auch.
//
// Lokal und nur lokal. Beim Bild ginge eine Seite hinaus, hier der ganze gelesene Text — Name,
// Anschrift, Kontonummer, Gehalt. Die Adresse zeigt deshalb ab Werk auf den eigenen Rechner.
var sprachmodell = builder.Configuration.GetSection(LanguageModelOptions.SectionName)
                       .Get<LanguageModelOptions>() ?? new LanguageModelOptions();

// Claude liest ein ganzes Blatt — und das ist die eine Stelle, an der ein Beleg das Haus
// verlässt. Überall sonst gilt hier das Gegenteil, siehe den Absatz darüber.
//
// Der Grund, aus dem es sie trotzdem gibt: Im Container läuft keine Texterkennung. Das
// mitgelieferte Programm ist ein Windows-Programm, die Anwendung läuft unter Linux. Ein
// abfotografiertes Blatt bekommt dort gar keinen Text — ohne ihn greift keine Leseregel,
// keine Suche und keine Zuordnung.
//
// Nichts geht von selbst hinaus. Es gibt keinen Nachlauf über den Bestand, sondern einen
// Knopf an einem einzelnen Beleg, und was zurückkommt, ist ein Vorschlag, den ein Mensch
// bestätigt. Ohne Schlüssel erscheint der Knopf nicht.
var claude = builder.Configuration.GetSection(ClaudeOptions.SectionName)
                 .Get<ClaudeOptions>() ?? new ClaudeOptions();

// Das Lokale zuerst. Wer beides eingerichtet hat, will nicht, dass der Beleg trotzdem
// hinausgeht — und hätte es andersherum nie bemerkt: Beide Wege liefern dieselbe Art
// Antwort, und nur die Rechnung des Anbieters verriete, welcher gelaufen ist.
//
// Was der lokale Leser nicht kann, ist ein Blatt ohne Textebene. Dafür bleibt der Weg nach
// draußen — aber als Entscheidung des Nutzers und nicht als stiller Rückfall.
// Beides zusammen in einer Ablage, aus der jeder Aufruf den geltenden Stand frisch holt.
//
// Bis zum 23.12.2026 stand hier ein if/else, das beim Start entschied, welche Leserklasse
// überhaupt registriert wird. Solange die Einstellung nur in der Umgebung stand, war das
// richtig: Sie konnte sich im Betrieb nicht ändern. Seit sie in der Anwendung einstellbar
// ist, war es die eine Stelle, an der ein Schalter nichts bewirkt hätte — gespeichert
// hätte er, und der Beleg wäre weiter zum alten Leser gegangen.
//
// Die Werte hier sind der Stand aus der Betriebsdatei. Er gilt, bis jemand in der Anwendung
// speichert; danach gilt die gespeicherte Zeile (siehe weiter unten, beim Start).
builder.Services.AddSingleton(new AiSettingsStore(sprachmodell, claude));

// Alle drei Leser werden gebaut, auch der, den der Stand gerade nicht vorsieht. Das kostet
// nichts: Keiner nimmt beim Bauen eine Verbindung auf. Die Frist steht nicht mehr am Client,
// sondern je Aufruf — <c>HttpClient.Timeout</c> lässt sich später nicht mehr ändern.
builder.Services.AddHttpClient<OllamaActionFinder>(
    client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddHttpClient<OllamaDocumentReader>(
    client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddTransient<ClaudeDocumentReader>();
builder.Services.AddTransient<NoDocumentReader>();
builder.Services.AddTransient<NoDocumentActionFinder>();

builder.Services.AddTransient<IDocumentActionFinder, SettingsActionFinder>();
// Ein Gegenstand, zwei Vertraege: Wer liest, und wer entscheidet, wer liest. Getrennt
// angemeldet waeren es zwei Weichen, die auseinanderlaufen koennen.
// Fest der oertliche und nicht die Wahl: Wer einen Tag im Stapel nachtraegt, soll keinen
// Leser bekommen koennen, der den Beleg hinausschickt.
builder.Services.AddTransient<ILocalDateReader>(
    dienste => dienste.GetRequiredService<OllamaDocumentReader>());
builder.Services.AddTransient<SettingsDocumentReader>();
builder.Services.AddTransient<IDocumentReader>(
    dienste => dienste.GetRequiredService<SettingsDocumentReader>());
builder.Services.AddTransient<IDocumentReaderChoice>(
    dienste => dienste.GetRequiredService<SettingsDocumentReader>());

// Der Leser hinter derselben Art Schnittstelle, und hinter ihm zwei: die Textebene eines PDF
// und, für Fotos und Scans, eine Texterkennung. Welcher zuständig ist, entscheiden die ersten
// Bytes der Datei.
//
// Originale von Versicherung und Bank tragen eine Textebene und brauchen keine Erkennung — der
// Beleg-Weg hängt nicht an ihr. Ist keine eingerichtet, wird ein Bild abgelegt und als
// ungelesen gemeldet; genau so war es, bevor es sie gab.
var ocrOptions = builder.Configuration.GetSection(OcrOptions.SectionName)
                     .Get<OcrOptions>() ?? new OcrOptions();

// Nichts eingetragen heißt nicht: nichts da. Unter Windows baut die API das Erkennungsprogramm
// mit und legt es neben sich; dort wird es gefunden, ohne dass jemand einen Pfad einträgt, der
// auf jedem Rechner anders aussieht. Ein eingetragener Pfad behält den Vorrang.
if (string.IsNullOrWhiteSpace(ocrOptions.Command)
    && OcrOptions.BundledCommand(AppContext.BaseDirectory) is { } mitgeliefert)
{
    ocrOptions.Command = mitgeliefert;
}
builder.Services.AddSingleton(ocrOptions);
builder.Services.AddSingleton<PdfPigTextReader>();
builder.Services.AddSingleton<ImageTextReader>();
builder.Services.AddSingleton<IPdfTextReader, ScanTextReader>();

builder.Services.AddScoped<PensionGrowthService>();
builder.Services.AddScoped<ObjectLabelService>();
builder.Services.AddScoped<DocumentService>();
builder.Services.AddScoped<DocumentFolderService>();
builder.Services.AddScoped<DocumentActionService>();
builder.Services.AddScoped<DocumentReadingService>();
builder.Services.AddScoped<InboxReadService>();
builder.Services.AddScoped<TaskService>();
builder.Services.AddScoped<MailAccountService>();
builder.Services.AddScoped<AiSettingsService>();
builder.Services.AddScoped<MailIntakeService>();
builder.Services.AddScoped<NewsletterService>();

// Der Ausgang zum Abmelden. Eigener Name, damit er seine eigene Frist hat: Ein Verteiler,
// der nicht antwortet, darf den Abruf nicht aufhalten.
//
// Keine Kennung im Kopf. Die Abmeldeadresse traegt die des Empfaengers ohnehin, und was
// darueber hinausgeht, erfuehre der Verteiler nur von uns.
builder.Services.AddHttpClient(NewsletterService.Ausgang, client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestHeaders.Add("User-Agent", "FinanzApp/0.4 (privater Haushalt)");
});
builder.Services.AddScoped<CalendarService>();
builder.Services.AddScoped<AnlagenService>();
builder.Services.AddScoped<MedicalBillService>();
builder.Services.AddScoped<ChargingService>();
builder.Services.AddScoped<PolicyService>();
builder.Services.AddScoped<VehicleService>();
builder.Services.AddScoped<PurchaseService>();
builder.Services.AddScoped<ScanInboxService>();
builder.Services.AddScoped<CreateFormService>();
builder.Services.AddScoped<ParticipationService>();
builder.Services.AddScoped<PropertyService>();
builder.Services.AddScoped<TransferService>();

// Der Weg zur Bank für einen Auftrag. Dieselbe Bauart wie beim Abruf: eine Schnittstelle,
// damit alles, was vor dem Auftrag entschieden wird, ohne Bank prüfbar bleibt.
builder.Services.AddScoped<IBankTransferSource, FinTsTransferSource>();
builder.Services.AddScoped<LiquidityService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<HoldingsService>();
builder.Services.AddScoped<DocumentTypeService>();
builder.Services.AddScoped<EmploymentService>();
builder.Services.AddSingleton<OrderCsvParser>();
builder.Services.AddScoped<DepotTradeService>();
builder.Services.AddScoped<DepotStatementService>();
builder.Services.AddScoped<HealthBalanceService>();
builder.Services.AddScoped<DocumentScanService>();
builder.Services.AddSingleton<AssetSheetParser>();
builder.Services.AddScoped<ScanIntakeService>();

// Das Nachziehen einer gewachsenen Ablage. Ohne eingetragenen Ordner tut es nichts, und das
// ist die Voreinstellung: Welchen Ordner jemand nachziehen will, weiss nur er selbst.
builder.Services.AddSingleton(
    builder.Configuration.GetSection(ArchiveOptions.SectionName).Get<ArchiveOptions>()
    ?? new ArchiveOptions());
builder.Services.AddScoped<ArchiveImportService>();
builder.Services.AddScoped<PolicyValueImportService>();
builder.Services.AddScoped<TaxYearService>();

// ── Bankzugang ────────────────────────────────────────────────────────────────────────────
//
// Nur die Produktangaben; der Zugang zu einer Bank steht am Konto. Beim Start wird nichts
// geprüft: Ein Konto ohne Bankzugang ist kein Mangel, und wer keinen Abruf will, soll nicht
// jedes Mal daran erinnert werden. Was fehlt, sagt die Prüfung dem, der gerade abruft.
var bankOptions = builder.Configuration.GetSection(BankAccessOptions.SectionName)
                      .Get<BankAccessOptions>() ?? new BankAccessOptions();
builder.Services.AddSingleton(bankOptions);
builder.Services.AddScoped<BankAccessService>();

// Der Umsatzabruf. Eigene Quelle, weil es eine andere Frage ist — was beide brauchen, steht in
// FinTsDialog. Er endet in derselben Vorschau wie ein hochgeladener Auszug und bucht nichts.
builder.Services.AddSingleton<IBankStatementSource, FinTsStatementSource>();
builder.Services.AddScoped<BankStatementService>();

// Der Abgleich zwischen gerechnetem und tatsächlichem Stand. Kein Bankdienst: Er schreibt nur,
// was ihm gesagt wird, und das kann genauso gut von Hand kommen.
builder.Services.AddScoped<BalanceCheckpointService>();

// Hier stand ein fester Filter, der das Protokoll der FinTS-Bibliothek unterhalb von
// „Warnung“ abschnitt — mit der Begründung, in ihrem Nachrichtenstrom stehe die PIN.
//
// Das ist nachgemessen und trifft nicht zu: Die Bibliothek ersetzt PIN und Benutzerkennung
// durch XXXXXX, bevor sie eine Zeile abgibt (siehe BankDialogLoggingTests). Der feste Filter
// hat dafür etwas anderes gekostet — er übersteuert jede Einstellung, auch die in
// appsettings.json, und damit war ein Abbruch beim Zerlegen der Bankantwort nicht
// aufzuklären: Man sah, dass die Antwort unlesbar war, nie, was die Bank geschickt hatte.
//
// Die Stufe steht jetzt allein in appsettings.json, voreingestellt auf „Warnung“. Wer sie
// anhebt, bekommt den Dialog — ohne Zugangsdaten, aber mit Bankleitzahl, Kontonummer und
// Saldo. Das sagt der Kommentar dort, und es ist eine Entscheidung, die jemand treffen soll,
// statt sie nicht treffen zu können.

// ── Kurse ─────────────────────────────────────────────────────────────────────────────────
var quoteOptions = builder.Configuration.GetSection(QuoteOptions.SectionName)
                       .Get<QuoteOptions>() ?? new QuoteOptions();
builder.Services.AddSingleton(quoteOptions);

// Die Quelle ist inoffiziell und darf es sein: die Kurszeitreihe gehört der Anwendung, und
// bewertet wird immer aus ihr. Fällt die Quelle aus, bleibt alles stehen — nur das Datum wird
// älter, und das steht sichtbar dabei.
builder.Services.AddHttpClient<IQuoteSource, BoerseFrankfurtQuoteSource>(client =>
{
    client.BaseAddress = new Uri("https://api.boerse-frankfurt.de/");
    client.Timeout = TimeSpan.FromSeconds(quoteOptions.TimeoutSeconds);
    client.DefaultRequestHeaders.Add("Accept", "application/json");
    client.DefaultRequestHeaders.Add("User-Agent", "FinanzApp/0.4 (privater Haushalt)");
});

builder.Services.AddScoped<QuoteService>();

// Pull nach Zeitplan, nie beim Seitenaufruf.
builder.Services.AddHostedService<QuoteRefreshWorker>();

// ── Postfachabruf ─────────────────────────────────────────────────────────────────
// Derselbe Weg wie der Knopf am Postfach, nur ohne jemanden, der ihn drueckt. Der Zeitplan
// veraendert am Postfach nichts: Er liest, legt ab und merkt sich die Nummer.
var mailFetchOptions = builder.Configuration.GetSection(MailFetchOptions.SectionName)
                           .Get<MailFetchOptions>() ?? new MailFetchOptions();
builder.Services.AddSingleton(mailFetchOptions);
builder.Services.AddHostedService<MailFetchWorker>();
builder.Services.AddHostedService<InboxReadWorker>();

var app = builder.Build();

// Beim Start einmal sagen, ob Scans gelesen werden koennen.
//
// Ohne Erkennung bekommt ein eingescanntes Blatt gar keinen Text, und ohne Text greift keine
// Leseregel und findet keine Suche. Der Beleg liegt dann da und ist nicht wiederzufinden --
// lautlos. Wer danach sucht, sucht im Leseweg und nicht an der Stelle, an der es fehlt.
app.Logger.LogInformation(
    string.IsNullOrWhiteSpace(ocrOptions.Command)
        ? "Texterkennung: keine eingerichtet. Eingescannte Blaetter bekommen keinen Text."
        : "Texterkennung: {Befehl}, Sprache {Sprache}.",
    ocrOptions.Command, ocrOptions.Language);

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<FinanzAppDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Schema");

    // Migrationen statt EnsureCreated: das Schema wächst mit den Erweiterungen, und ein
    // bestehender Datenbestand überlebt eine neue Fassung.
    // Dieselbe Regel wie beim Postausgang: Was nicht steht, wie es stehen sollte, gehört
    // beim Start ins Protokoll und nicht erst in die Suche danach.
    if (betrieb.AllowInsecureHttp && !app.Environment.IsDevelopment())
    {
        logger.LogWarning(
            "Betrieb:AllowInsecureHttp ist gesetzt: Die Anmeldung läuft auch über http, "
            + "und das Sitzungs-Cookie geht dabei ungeschützt über die Leitung. Nur "
            + "vertretbar, wo die Leitung selbst geschützt ist.");
    }

    await SchemaStartup.MigrateAsync(db, logger);

    // Erst jetzt, denn vorher gibt es die Tabelle nicht. Steht keine Zeile da, bleibt der
    // Stand aus der Betriebsdatei — genau wie vor dem 23.12.2026.
    await scope.ServiceProvider.GetRequiredService<AiSettingsService>()
        .UebernehmenBeimStartAsync(logger);

    await SeedData.EnsureSeededAsync(
        db,
        scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>(),
        scope.ServiceProvider.GetRequiredService<DocumentPathService>());

    // Die Kurszeitreihe aus dem holen, was längst im Haus ist: jede Ausführung und jede
    // Position eines Bestandsnachweises trägt einen Kurs mit Datum. Die frei zugängliche
    // Quelle gibt keine Vergangenheit heraus — ohne diesen Rückgriff bliebe der Verlauf
    // monatelang leer, obwohl die Punkte da sind. Der Lauf ist wiederholbar und überschreibt
    // nichts Abgerufenes.
    await QuoteStartup.BackfillAsync(scope.ServiceProvider, db, logger);
}

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}

// Im Entwicklungsbetrieb soll der Browser jede Datei nachfragen, statt sie zu raten.
//
// Ohne Cache-Control schätzt er selbst, wie lange eine Datei frisch bleibt — üblicherweise ein
// Zehntel ihres Alters. Eine eben geänderte Datei gilt damit ein paar Minuten als gültig, und
// genau in dieses Fenster fällt das Neuladen nach einer Änderung: der Entwickler sieht neues
// Markup mit altem Stylesheet und sucht den Fehler im Code. Mit „no-cache“ behält der Browser
// die Datei, fragt aber jedes Mal nach — ist sie unverändert, kommt 304 zurück.
//
// **Als Middleware und nicht als Einstellung der Dateiauslieferung.** Der erste Anlauf hing an
// UseStaticFiles und griff damit an den beiden Dateien vorbei, auf die es ankommt:
// „/“ liefert MapFallbackToFile aus, die Startliste des Frameworks UseBlazorFrameworkFiles —
// beide bringen ihre eigene Auslieferung mit. Übrig blieb ein Browser, der neues CSS holte und
// die alte Laufzeit startete, und eine Seite, die mit 404 auf eine Datei stehen blieb, die es
// nie gab.
//
// **Auch im Betrieb, und das war einmal anders.** Hier stand „nur in der Entwicklung; im
// Betrieb ändert sich zwischen zwei Besuchen nichts“. Für diese Aufstellung trifft das nicht
// zu: Der Container wird aus dem Quelltext neu gebaut, sooft sich etwas ändert, und dann sind
// Markup und Stilblatt neu, während der Browser noch die alten hält.
//
// Gemessen am 10.12.2026: Nach dem Einbau des Dunkelmodus lieferte der Server eine
// industry.css von 15.360 Bytes, der Browser benutzte 12.158 aus seinem Speicher — und keine
// einzige Regel des Dunkelmodus kam an. Die Seite sah aus wie vorher, ohne Fehlermeldung.
//
// Der Preis ist eine Rückfrage je Datei und Aufruf. Ist sie unverändert, antwortet der Server
// mit 304 und ohne Rumpf — im Heimnetz mit zwei Benutzern nicht messbar. Dafür sieht jeder
// nach jedem Neubau das, was wirklich ausgeliefert wird.
app.Use(async (context, next) =>
{
    // Beim Start der Antwort gesetzt: Später käme der Kopf zu spät, früher überschriebe
    // ihn die Auslieferung, die ihn selbst setzt.
    context.Response.OnStarting(() =>
    {
        context.Response.Headers.CacheControl = "no-cache";
        return Task.CompletedTask;
    });

    await next();
});

app.UseBlazorFrameworkFiles();
app.UseStaticFiles();

app.UseRateLimiter();
app.UseAuthentication();

// Der Haushalt der Anfrage kommt aus dem Anmelde-Cookie und nirgendwo sonst. Ohne Anmeldung
// bleibt er 0 — dann findet der Abfragefilter im DbContext nichts.
app.Use(async (context, next) =>
{
    var current = context.RequestServices.GetRequiredService<CurrentUser>();
    if (current.HouseholdId is { } householdId)
    {
        var db = context.RequestServices.GetRequiredService<FinanzAppDbContext>();
        db.CurrentHouseholdId = householdId;

        // Zweite Stufe: welche Konten dieser Benutzer sehen darf. Ohne ihn bleibt der Wert 0,
        // und der Filter zeigt nur, was auf „Haushalt“ steht — weniger, nie mehr.
        db.CurrentUserId = current.UserId ?? 0;

        // Dritte Stufe: die Rolle. Sie entscheidet, wer das Protokoll lesen darf. Ohne
        // Anmeldung bleibt sie leer — und das Protokoll damit auch.
        db.CurrentUserRole = current.Role;
    }

    await next();
});

app.UseAuthorization();

// Welche Aufstellung hier antwortet — und ob sie wirklich antwortet.
//
// Vor diesem Endpunkt gab es keinen Gesundheitstest. Geprüft wurde mit
// "curl /api/health", und das lieferte verlässlich 200 — aber nicht von der API,
// sondern von MapFallbackToFile weiter unten: Jeder unbekannte Pfad bekommt die
// Startseite des Clients, mit Erfolgsmeldung. Eine Prüfung, die auch dann gelingt,
// wenn nichts läuft außer dem Webserver, prüft nichts.
//
// Dieser hier steht VOR dem Rückfall, antwortet mit JSON statt HTML und fasst die
// Datenbank an. Ohne Anmeldung, weil ein Test, der erst eine Sitzung braucht, zum
// Starten der Anwendung nichts taugt. Preisgegeben wird dabei nichts, was nicht
// ohnehin an der Tür steht.
app.MapGet("/api/instanz", async (
        OperationOptions betrieb, FinanzAppDbContext db, CancellationToken ct) =>
    Results.Ok(new FinanzApp.Shared.Contracts.InstanceInfoDto
    {
        // Der Singleton, nicht IOptions<>: So ist OperationOptions hier registriert
        // (AddSingleton weiter oben). Mit IOptions<> kam ein leeres Standardobjekt
        // heraus — der Wert stand im Behaelter und hatte am Ziel keinen Schreiber.
        Label = betrieb.InstanceLabel,
        DatabaseReachable = await db.Database.CanConnectAsync(ct),
    })).AllowAnonymous();

app.MapAuth();
app.MapApi();
app.MapExtensions();
app.MapMailbox();
app.MapAiSettings();
app.MapFallbackToFile("index.html");

app.Run();
