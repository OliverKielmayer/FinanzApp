# Der Ordnerdienst: was in den Scaneingang faellt, geht an die Anwendung.
#
# Eigenes Abbild und eigener Container, weil es ein eigener Lebenslauf ist: Er darf neu starten,
# ohne die Anwendung mitzunehmen, und er darf fehlen, ohne dass sie es merkt.
#
# runtime und nicht aspnet: Der Dienst hoert auf keinem Port, er ruft nur an.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props ./
COPY src/FinanzApp.Shared/FinanzApp.Shared.csproj src/FinanzApp.Shared/
COPY src/FinanzApp.Mail/FinanzApp.Mail.csproj src/FinanzApp.Mail/
COPY src/FinanzApp.Ordnerdienst/FinanzApp.Ordnerdienst.csproj src/FinanzApp.Ordnerdienst/
RUN dotnet restore src/FinanzApp.Ordnerdienst/FinanzApp.Ordnerdienst.csproj

COPY src/ src/
RUN dotnet publish src/FinanzApp.Ordnerdienst/FinanzApp.Ordnerdienst.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime

# Zeitzonen liegen im Abbild; gesetzt wird TZ in docker-compose.yml.
WORKDIR /app
COPY --from=build /app .

ENTRYPOINT ["dotnet", "FinanzApp.Ordnerdienst.dll"]
