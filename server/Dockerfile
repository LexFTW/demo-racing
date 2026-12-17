# Online league server (server/GameServer). Built from the repository root, because it compiles
# src/Simulation, src/Domain and src/Online:  docker build -f server/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /repo
COPY src/Simulation src/Simulation
COPY src/Domain src/Domain
COPY src/Online src/Online
COPY server/GameServer server/GameServer
RUN dotnet publish server/GameServer/GameServer.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /out .
COPY data/drivers.json data/drivers.json
ENV PORT=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "GameServer.dll"]
