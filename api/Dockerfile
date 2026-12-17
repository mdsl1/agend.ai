# Estágio 1: Desenvolvimento (hot-reload + dotnet-ef)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS dev
WORKDIR /app

RUN dotnet tool install --global dotnet-ef --version "10.*"
ENV PATH="$PATH:/root/.dotnet/tools"

ENV DOTNET_USE_POLLING_FILE_WATCHER=1
ENV ASPNETCORE_URLS="http://+:5000"

EXPOSE 5000

CMD ["dotnet", "watch", "run", "--project", "src/AgendAi.API/AgendAi.API.csproj", "--urls", "http://0.0.0.0:5000"]


# Estágio 2: Build/publish (em prod)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY AgendAi.slnx ./
COPY src/AgendAi.Domain/AgendAi.Domain.csproj src/AgendAi.Domain
COPY src/AgendAi.Application/AgendAi.Application.csproj src/AgendAi.Application
COPY src/AgendAi.Infrastructure/AgendAi.Infrastructure.csproj src/AgendAi.Infrastructure
COPY src/AgendAi.API/AgendAi.API.csproj src/AgendAi.API

RUN dotnet restore src/AgendAi.API/AgendAi.API.csproj

COPY src/ src/
RUN dotnet publish src/AgendAi.API/AgendAi.API.csproj -c Release -o /app/publish --no-restore


# Estágio 3: Imagem final de produção (enxuta e não root)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS prod
WORKDIR /app

ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_URLS=http://+:5000

COPY --from=build /app/publish ./

USER $APP_UID
EXPOSE 5000

ENTRYPOINT [ "dotnet", "AgendAi.API.dll" ]