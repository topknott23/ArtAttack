# Build stage (.NET 10 SDK)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ArtAttack.Shared/ArtAttack.Shared.csproj ArtAttack.Shared/
COPY ArtAttack.Client/ArtAttack.Client.csproj ArtAttack.Client/
COPY ArtAttack.Server/ArtAttack.Server.csproj ArtAttack.Server/
RUN dotnet restore ArtAttack.Server/ArtAttack.Server.csproj

COPY ArtAttack.Shared/ ArtAttack.Shared/
COPY ArtAttack.Client/ ArtAttack.Client/
COPY ArtAttack.Server/ ArtAttack.Server/

RUN dotnet publish ArtAttack.Server/ArtAttack.Server.csproj -c Release -o /app/publish

# Runtime stage (.NET 10 ASP.NET Core)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet", "ArtAttack.Server.dll"]
