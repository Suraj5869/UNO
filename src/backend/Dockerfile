FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Uno.Api/Uno.Api.csproj Uno.Api/
COPY Uno.GameEngine/Uno.GameEngine.csproj Uno.GameEngine/
RUN dotnet restore Uno.Api/Uno.Api.csproj
COPY Uno.Api/ Uno.Api/
COPY Uno.GameEngine/ Uno.GameEngine/
RUN dotnet publish Uno.Api/Uno.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_HTTP_PORTS=10000
EXPOSE 10000
USER $APP_UID
ENTRYPOINT ["dotnet", "Uno.Api.dll"]
