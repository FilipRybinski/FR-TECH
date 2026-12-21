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
COPY ["microservices/Identity/Identity.Contracts/Identity.Contracts.csproj", "microservices/Identity/Identity.Contracts/"]
COPY ["microservices/InternalClient/InternalClient/InternalClient.csproj", "microservices/InternalClient/InternalClient/"]
COPY ["microservices/Mailer/Mailer.Contracts/Mailer.Contracts.csproj", "microservices/Mailer/Mailer.Contracts/"]
COPY ["microservices/Notification/Notification.Contracts/Notification.Contracts.csproj", "microservices/Notification/Notification.Contracts/"]
COPY ["microservices/PhotoDrop/PhotoDrop.Api/PhotoDrop.Api.csproj", "microservices/PhotoDrop/PhotoDrop.Api/"]
COPY ["microservices/PhotoDrop/PhotoDrop.Application/PhotoDrop.Application.csproj", "microservices/PhotoDrop/PhotoDrop.Application/"]
COPY ["microservices/PhotoDrop/PhotoDrop.Core/PhotoDrop.Core.csproj", "microservices/PhotoDrop/PhotoDrop.Core/"]
COPY ["microservices/PhotoDrop/PhotoDrop.Infrastructure/PhotoDrop.Infrastructure.csproj", "microservices/PhotoDrop/PhotoDrop.Infrastructure/"]
COPY ["microservices/Shared/Shared.Application/Shared.Application.csproj", "microservices/Shared/Shared.Application/"]
COPY ["microservices/Shared/Shared.Core/Shared.Core.csproj", "microservices/Shared/Shared.Core/"]
COPY ["microservices/Shared/Shared.Infrastructure/Shared.Infrastructure.csproj", "microservices/Shared/Shared.Infrastructure/"]

# The NuGet cache is a cache mount (not part of the image): every `dotnet` step needs the same mount.
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet restore "microservices/PhotoDrop/PhotoDrop.Api/PhotoDrop.Api.csproj"

# Sources of exactly the projects this service is built from.
COPY ["microservices/Identity/Identity.Contracts", "microservices/Identity/Identity.Contracts"]
COPY ["microservices/InternalClient/InternalClient", "microservices/InternalClient/InternalClient"]
COPY ["microservices/Mailer/Mailer.Contracts", "microservices/Mailer/Mailer.Contracts"]
COPY ["microservices/Notification/Notification.Contracts", "microservices/Notification/Notification.Contracts"]
COPY ["microservices/PhotoDrop/PhotoDrop.Api", "microservices/PhotoDrop/PhotoDrop.Api"]
COPY ["microservices/PhotoDrop/PhotoDrop.Application", "microservices/PhotoDrop/PhotoDrop.Application"]
COPY ["microservices/PhotoDrop/PhotoDrop.Core", "microservices/PhotoDrop/PhotoDrop.Core"]
COPY ["microservices/PhotoDrop/PhotoDrop.Infrastructure", "microservices/PhotoDrop/PhotoDrop.Infrastructure"]
COPY ["microservices/Shared/Shared.Application", "microservices/Shared/Shared.Application"]
COPY ["microservices/Shared/Shared.Core", "microservices/Shared/Shared.Core"]
COPY ["microservices/Shared/Shared.Infrastructure", "microservices/Shared/Shared.Infrastructure"]

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
WORKDIR "/src/microservices/PhotoDrop/PhotoDrop.Api"
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet publish "PhotoDrop.Api.csproj" --no-restore -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "PhotoDrop.Api.dll"]
