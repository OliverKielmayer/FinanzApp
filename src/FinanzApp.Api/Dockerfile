# Die Anwendung: API und Blazor-Client in einem Abbild.
#
# Ein Container und nicht zwei: Die API liefert den Client selbst aus (MapFallbackToFile), beide
# teilen sich einen Ursprung. Das ist der Grund, warum es hier kein CORS gibt und warum die
# Adresse der API nirgends eingebacken werden muss - der Client nimmt die, unter der er geladen
# wurde, und laeuft damit unter jedem Namen.
#
# Gebaut wird vom Wurzelverzeichnis aus (context: .), weil die API auf Client und Shared
# verweist. Die Texterkennung bleibt aussen vor: Sie zielt auf net10.0-windows, und der Schritt,
# der sie mitnimmt, haengt an einer Windows-Bedingung. Im Container gibt es sie also nicht, und
# das heisst: eingescannte Bilder werden abgelegt und nicht gelesen. PDFs mit Textebene sind
# davon nicht betroffen - das sind 135 der 172 Belege im echten Bestand.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Erst die Projektdateien, dann wiederherstellen. Nur so greift der Schichtenspeicher: Solange
# sich keine Abhaengigkeit aendert, wird nicht neu heruntergeladen - auch wenn sich der
# Quelltext aendert.
COPY Directory.Build.props ./
COPY src/FinanzApp.Shared/FinanzApp.Shared.csproj src/FinanzApp.Shared/
COPY src/FinanzApp.Client/FinanzApp.Client.csproj src/FinanzApp.Client/
COPY src/FinanzApp.Api/FinanzApp.Api.csproj src/FinanzApp.Api/
RUN dotnet restore src/FinanzApp.Api/FinanzApp.Api.csproj

COPY src/ src/
RUN dotnet publish src/FinanzApp.Api/FinanzApp.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# Zeitzonen und Sprachdaten liegen schon im Abbild - nachgemessen am 06.12.2026: Mit
# TZ=Europe/Berlin meldet der Container CET, 1234.56 wird zu "1.234,56", der Monat heisst
# "Dezember". Ein apt-get dafuer waere ueberfluessig.
#
# Gesetzt werden muss TZ trotzdem, und das geschieht in docker-compose.yml: Ohne die Variable
# laeuft der Container auf UTC. Faelligkeiten, Tagesgrenzen und der Kursabruf um 18:00
# verschoeben sich dann um eine Stunde, ohne dass irgendwo etwas danebensteht.
WORKDIR /app
COPY --from=build /app .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "FinanzApp.Api.dll"]
