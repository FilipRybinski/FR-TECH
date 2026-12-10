FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["microservices/PhotoDrop/PhotoDrop.Api/PhotoDrop.Api.csproj", "microservices/PhotoDrop/PhotoDrop.Api/"]
RUN dotnet restore "microservices/PhotoDrop/PhotoDrop.Api/PhotoDrop.Api.csproj"
COPY . .
WORKDIR "/src/microservices/PhotoDrop/PhotoDrop.Api"
RUN dotnet build "PhotoDrop.Api.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "PhotoDrop.Api.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "PhotoDrop.Api.dll"]
