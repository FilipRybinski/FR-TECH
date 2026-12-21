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
COPY ["microservices-tests/FrTech.Identity.Tests.Unit/FrTech.Identity.Tests.Unit.csproj", "microservices-tests/FrTech.Identity.Tests.Unit/"]
COPY ["microservices/ActionTokens/ActionTokens.Application/ActionTokens.Application.csproj", "microservices/ActionTokens/ActionTokens.Application/"]
COPY ["microservices/ActionTokens/ActionTokens.Contracts/ActionTokens.Contracts.csproj", "microservices/ActionTokens/ActionTokens.Contracts/"]
COPY ["microservices/ActionTokens/ActionTokens.Core/ActionTokens.Core.csproj", "microservices/ActionTokens/ActionTokens.Core/"]
COPY ["microservices/Identity/Identity.Api/Identity.Api.csproj", "microservices/Identity/Identity.Api/"]
COPY ["microservices/Identity/Identity.Application/Identity.Application.csproj", "microservices/Identity/Identity.Application/"]
COPY ["microservices/Identity/Identity.Contracts/Identity.Contracts.csproj", "microservices/Identity/Identity.Contracts/"]
COPY ["microservices/Identity/Identity.Core/Identity.Core.csproj", "microservices/Identity/Identity.Core/"]
COPY ["microservices/Identity/Identity.Infrastructure/Identity.Infrastructure.csproj", "microservices/Identity/Identity.Infrastructure/"]
COPY ["microservices/InternalClient/InternalClient/InternalClient.csproj", "microservices/InternalClient/InternalClient/"]
COPY ["microservices/Mailer/Mailer.Contracts/Mailer.Contracts.csproj", "microservices/Mailer/Mailer.Contracts/"]
COPY ["microservices/Shared/Shared.Application/Shared.Application.csproj", "microservices/Shared/Shared.Application/"]
COPY ["microservices/Shared/Shared.Core/Shared.Core.csproj", "microservices/Shared/Shared.Core/"]
COPY ["microservices/Shared/Shared.Infrastructure/Shared.Infrastructure.csproj", "microservices/Shared/Shared.Infrastructure/"]

# The NuGet cache is a cache mount (not part of the image): every `dotnet` step needs the same mount.
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet restore "microservices/Identity/Identity.Api/Identity.Api.csproj" \
    && dotnet restore "microservices-tests/FrTech.Identity.Tests.Unit/FrTech.Identity.Tests.Unit.csproj"

# Sources of exactly the projects this service is built from.
COPY ["microservices-tests/FrTech.Identity.Tests.Unit", "microservices-tests/FrTech.Identity.Tests.Unit"]
COPY ["microservices/ActionTokens/ActionTokens.Application", "microservices/ActionTokens/ActionTokens.Application"]
COPY ["microservices/ActionTokens/ActionTokens.Contracts", "microservices/ActionTokens/ActionTokens.Contracts"]
COPY ["microservices/ActionTokens/ActionTokens.Core", "microservices/ActionTokens/ActionTokens.Core"]
COPY ["microservices/Identity/Identity.Api", "microservices/Identity/Identity.Api"]
COPY ["microservices/Identity/Identity.Application", "microservices/Identity/Identity.Application"]
COPY ["microservices/Identity/Identity.Contracts", "microservices/Identity/Identity.Contracts"]
COPY ["microservices/Identity/Identity.Core", "microservices/Identity/Identity.Core"]
COPY ["microservices/Identity/Identity.Infrastructure", "microservices/Identity/Identity.Infrastructure"]
COPY ["microservices/InternalClient/InternalClient", "microservices/InternalClient/InternalClient"]
COPY ["microservices/Mailer/Mailer.Contracts", "microservices/Mailer/Mailer.Contracts"]
COPY ["microservices/Shared/Shared.Application", "microservices/Shared/Shared.Application"]
COPY ["microservices/Shared/Shared.Core", "microservices/Shared/Shared.Core"]
COPY ["microservices/Shared/Shared.Infrastructure", "microservices/Shared/Shared.Infrastructure"]

WORKDIR "/src/microservices-tests/FrTech.Identity.Tests.Unit"
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet test --no-restore -c $BUILD_CONFIGURATION

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
WORKDIR "/src/microservices/Identity/Identity.Api"
RUN --mount=type=cache,id=nuget,sharing=locked,target=/root/.nuget/packages \
    dotnet publish "Identity.Api.csproj" --no-restore -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Identity.Api.dll"]
