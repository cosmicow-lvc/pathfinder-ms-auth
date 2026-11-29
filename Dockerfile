FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY ["ms-auth/ms-auth.csproj", "ms-auth/"]
RUN dotnet restore "ms-auth/ms-auth.csproj"

COPY ms-auth/ ms-auth/
RUN dotnet publish "ms-auth/ms-auth.csproj" \
    --configuration Release \
    --no-restore \
    --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "ms-auth.dll"]
