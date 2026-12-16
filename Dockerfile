# Rift Voice server image, published by CI to ghcr.io/thomas-bsn/riftvoice-server.
# Built on the CI machine's own platform and cross-published for each target (no slow emulated build).
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0 AS build
ARG TARGETARCH
WORKDIR /src
COPY global.json ./
COPY LoLProximityChat.Server/LoLProximityChat.Server.csproj LoLProximityChat.Server/
RUN dotnet restore LoLProximityChat.Server -a $TARGETARCH
COPY LoLProximityChat.Server/ LoLProximityChat.Server/
RUN dotnet publish LoLProximityChat.Server -c Release -a $TARGETARCH --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV PORT=8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "LoLProximityChat.Server.dll"]
