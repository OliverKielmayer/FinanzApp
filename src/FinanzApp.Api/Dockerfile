# Die Anwendung: API und Blazor-Client in einem Abbild.
#
# Ein Container und nicht zwei: Die API liefert den Client selbst aus (MapFallbackToFile), beide
# teilen sich einen Ursprung. Das ist der Grund, warum es hier kein CORS gibt und warum die
# Adresse der API nirgends eingebacken werden muss - der Client nimmt die, unter der er geladen
# wurde, und laeuft damit unter jedem Namen.
#
# Gebaut wird vom Wurzelverzeichnis aus (context: .), weil die API auf Client und Shared
# verweist.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Erst die Projektdateien, dann wiederherstellen. Nur so greift der Schichtenspeicher: Solange
# sich keine Abhaengigkeit aendert, wird nicht neu heruntergeladen - auch wenn sich der
# Quelltext aendert.
COPY Directory.Build.props ./
COPY src/FinanzApp.Shared/FinanzApp.Shared.csproj src/FinanzApp.Shared/
COPY src/FinanzApp.Client/FinanzApp.Client.csproj src/FinanzApp.Client/
COPY src/FinanzApp.Mail/FinanzApp.Mail.csproj src/FinanzApp.Mail/
COPY src/FinanzApp.Api/FinanzApp.Api.csproj src/FinanzApp.Api/
COPY src/FinanzApp.Texterkennung.Tesseract/FinanzApp.Texterkennung.Tesseract.csproj src/FinanzApp.Texterkennung.Tesseract/
RUN dotnet restore src/FinanzApp.Api/FinanzApp.Api.csproj \
 && dotnet restore src/FinanzApp.Texterkennung.Tesseract/FinanzApp.Texterkennung.Tesseract.csproj

COPY src/ src/
RUN dotnet publish src/FinanzApp.Api/FinanzApp.Api.csproj -c Release -o /app --no-restore

# Die Texterkennung kommt mit, so wie unter Windows auch - nur ist es dort ein anderes
# Programm. Beide heissen gleich und antworten gleich; die API sucht neben sich im Ordner
# "texterkennung" und muss nicht wissen, welches davon sie findet.
RUN dotnet publish src/FinanzApp.Texterkennung.Tesseract/FinanzApp.Texterkennung.Tesseract.csproj \
    -c Release -o /app/texterkennung --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# Tesseract samt deutschem Sprachpaket.
#
# Ohne das bekommt ein eingescanntes Blatt im Container gar keinen Text - und ohne Text greift
# keine Leseregel, findet keine Suche und steht kein Datum vom Blatt. Das betrifft jedes Foto
# vom Telefon und jeden Flachbettscan: ein Bild in einem PDF-Umschlag, null Schriftobjekte.
#
# Das deutsche Paket ist kein Beiwerk. Eine englische Erkennung verliest deutsche Woerter,
# ohne es zu melden - sie liefert Text, nur den falschen.
#
# Das kostet rund hundert Megabyte im Abbild. Gemessen an einem Beleg, der stumm in der Ablage
# liegt und den niemand wiederfindet, ist das billig.
#
# "osd" ist die Ausrichtungserkennung, und sie steht hier ausdruecklich. Bisher kam sie nur
# als Beifang von tesseract-ocr mit.
#
# Seit sie im ERSTEN Lauf steht (--psm 1), haengt nicht mehr bloss ein verdrehtes Blatt an ihr,
# sondern jeder Beleg: Ohne die Datei scheitert der Lauf. Das Programm faellt dann auf den Lauf
# ohne Seitenmodus zurueck und liest weiter - still, und ein quer liegendes Blatt kaeme wieder
# als Kauderwelsch durch. Am Verhalten waere nicht zu sehen, warum.
RUN apt-get update \
 && apt-get install -y --no-install-recommends tesseract-ocr tesseract-ocr-deu tesseract-ocr-osd \
 && rm -rf /var/lib/apt/lists/*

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
