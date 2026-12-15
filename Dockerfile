# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Monitoring.Blazor.csproj ./
RUN dotnet restore Monitoring.Blazor.csproj

COPY . .
RUN dotnet publish Monitoring.Blazor.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .
COPY appsettings.Docker.json ./appsettings.json

USER $APP_UID

ENTRYPOINT ["dotnet", "Monitoring.Blazor.dll"]
