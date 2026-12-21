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
COPY ["microservices-tests/FrTech.FeatureFlags.Tests.Unit/FrTech.FeatureFlags.Tests.Unit.csproj", "microservices-tests/FrTech.FeatureFlags.Tests.Unit/"]
COPY ["microservices/FeatureFlags/FeatureFlags.Api/FeatureFlags.Api.csproj", "microservices/FeatureFlags/FeatureFlags.Api/"]
COPY ["microservices/FeatureFlags/FeatureFlags.Application/FeatureFlags.Application.csproj", "microservices/FeatureFlags/FeatureFlags.Application/"]
COPY ["microservices/FeatureFlags/FeatureFlags.Core/FeatureFlags.Core.csproj", "microservices/FeatureFlags/FeatureFlags.Core/"]
COPY ["microservices/FeatureFlags/FeatureFlags.Infrastructure/FeatureFlags.Infrastructure.csproj", "microservices/FeatureFlags/FeatureFlags.Infrastructure/"]
COPY ["microservices/InternalClient/InternalClient/InternalClient.csproj", "microservices/InternalClient/InternalClient/"]
COPY ["microservices/Shared/Shared.Application/Shared.Application.csproj", "microservices/Shared/Shared.Application/"]
COPY ["microservices/Shared/Shared.Core/Shared.Core.csproj", "microservices/Shared/Shared.Core/"]
COPY ["microservices/Shared/Shared.Infrastructure/Shared.Infrastructure.csproj", "microservices/Shared/Shared.Infrastructure/"]

# The NuGet cache is a cache mount (not part of the image): every `dotnet` step needs the same mount.
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet restore "microservices/FeatureFlags/FeatureFlags.Api/FeatureFlags.Api.csproj" \
    && dotnet restore "microservices-tests/FrTech.FeatureFlags.Tests.Unit/FrTech.FeatureFlags.Tests.Unit.csproj"

# Sources of exactly the projects this service is built from.
COPY ["microservices-tests/FrTech.FeatureFlags.Tests.Unit", "microservices-tests/FrTech.FeatureFlags.Tests.Unit"]
COPY ["microservices/FeatureFlags/FeatureFlags.Api", "microservices/FeatureFlags/FeatureFlags.Api"]
COPY ["microservices/FeatureFlags/FeatureFlags.Application", "microservices/FeatureFlags/FeatureFlags.Application"]
COPY ["microservices/FeatureFlags/FeatureFlags.Core", "microservices/FeatureFlags/FeatureFlags.Core"]
COPY ["microservices/FeatureFlags/FeatureFlags.Infrastructure", "microservices/FeatureFlags/FeatureFlags.Infrastructure"]
COPY ["microservices/InternalClient/InternalClient", "microservices/InternalClient/InternalClient"]
COPY ["microservices/Shared/Shared.Application", "microservices/Shared/Shared.Application"]
COPY ["microservices/Shared/Shared.Core", "microservices/Shared/Shared.Core"]
COPY ["microservices/Shared/Shared.Infrastructure", "microservices/Shared/Shared.Infrastructure"]

WORKDIR "/src/microservices-tests/FrTech.FeatureFlags.Tests.Unit"
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet test --no-restore -c $BUILD_CONFIGURATION

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
WORKDIR "/src/microservices/FeatureFlags/FeatureFlags.Api"
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet publish "FeatureFlags.Api.csproj" --no-restore -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "FeatureFlags.Api.dll"]
