FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore first, so that code changes do not download the packages again.
COPY src/ExcursionSaaS.API/*.csproj src/ExcursionSaaS.API/
COPY src/ExcursionSaaS.Application/*.csproj src/ExcursionSaaS.Application/
COPY src/ExcursionSaaS.Domain/*.csproj src/ExcursionSaaS.Domain/
COPY src/ExcursionSaaS.Infrastructure/*.csproj src/ExcursionSaaS.Infrastructure/
RUN dotnet restore src/ExcursionSaaS.API
COPY src/ src/

FROM build AS publish-api
RUN dotnet publish src/ExcursionSaaS.API --no-restore --configuration Release --output /app

FROM build AS publish-migrations
# Keep the version equal to the EF Core packages.
RUN dotnet tool install dotnet-ef --version 9.0.23 --tool-path /tools
# EF Core starts the API to read its model. These values only let it start, and nothing connects.
RUN ConnectionStrings__DefaultConnection="Server=unused" \
    Jwt__Key="only-used-while-building-the-image" Jwt__Issuer=build Jwt__Audience=build \
    /tools/dotnet-ef migrations bundle --configuration Release --output /app/migrate \
    --project src/ExcursionSaaS.Infrastructure --startup-project src/ExcursionSaaS.API

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN mkdir uploads && chown "$APP_UID" uploads
ENV Uploads__Path=/app/uploads
USER $APP_UID

FROM runtime AS migrations
COPY --from=publish-migrations /app/migrate .
ENTRYPOINT ["./migrate"]

FROM runtime AS api
COPY --from=publish-api /app .
EXPOSE 8080
ENTRYPOINT ["dotnet", "ExcursionSaaS.API.dll"]
