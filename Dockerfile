# syntax=docker/dockerfile:1.7

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY src/Aurenor.Cards.Domain/Aurenor.Cards.Domain.csproj src/Aurenor.Cards.Domain/
COPY src/Aurenor.Cards.Api/Aurenor.Cards.Api.csproj src/Aurenor.Cards.Api/
RUN dotnet restore src/Aurenor.Cards.Api/Aurenor.Cards.Api.csproj
COPY src/ src/
RUN dotnet publish src/Aurenor.Cards.Api/Aurenor.Cards.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8084 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8084
# Non-root user shipped with the .NET 8 images
USER app
ENTRYPOINT ["dotnet", "Aurenor.Cards.Api.dll"]
