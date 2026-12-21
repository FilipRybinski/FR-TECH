# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src

# Project files first: the restore layer stays cached until a csproj or a package changes.
COPY ["microservices/InternalClient/InternalClient/InternalClient.csproj", "microservices/InternalClient/InternalClient/"]
COPY ["microservices/Mailer/Mailer.Api/Mailer.Api.csproj", "microservices/Mailer/Mailer.Api/"]
COPY ["microservices/Mailer/Mailer.Contracts/Mailer.Contracts.csproj", "microservices/Mailer/Mailer.Contracts/"]
COPY ["microservices/Mailer/Mailer.Core/Mailer.Core.csproj", "microservices/Mailer/Mailer.Core/"]
COPY ["microservices/Mailer/Mailer.Infrastructure/Mailer.Infrastructure.csproj", "microservices/Mailer/Mailer.Infrastructure/"]
COPY ["microservices/Shared/Shared.Application/Shared.Application.csproj", "microservices/Shared/Shared.Application/"]
COPY ["microservices/Shared/Shared.Core/Shared.Core.csproj", "microservices/Shared/Shared.Core/"]
COPY ["microservices/Shared/Shared.Infrastructure/Shared.Infrastructure.csproj", "microservices/Shared/Shared.Infrastructure/"]

# The NuGet cache is a cache mount (not part of the image): every `dotnet` step needs the same mount.
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet restore "microservices/Mailer/Mailer.Api/Mailer.Api.csproj"

# Sources of exactly the projects this service is built from.
COPY ["microservices/InternalClient/InternalClient", "microservices/InternalClient/InternalClient"]
COPY ["microservices/Mailer/Mailer.Api", "microservices/Mailer/Mailer.Api"]
COPY ["microservices/Mailer/Mailer.Contracts", "microservices/Mailer/Mailer.Contracts"]
COPY ["microservices/Mailer/Mailer.Core", "microservices/Mailer/Mailer.Core"]
COPY ["microservices/Mailer/Mailer.Infrastructure", "microservices/Mailer/Mailer.Infrastructure"]
COPY ["microservices/Shared/Shared.Application", "microservices/Shared/Shared.Application"]
COPY ["microservices/Shared/Shared.Core", "microservices/Shared/Shared.Core"]
COPY ["microservices/Shared/Shared.Infrastructure", "microservices/Shared/Shared.Infrastructure"]

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
WORKDIR "/src/microservices/Mailer/Mailer.Api"
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet publish "Mailer.Api.csproj" --no-restore -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Mailer.Api.dll"]
