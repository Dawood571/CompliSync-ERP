# ─── Build stage ───
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# Copy project and restore
COPY *.csproj ./
RUN dotnet restore

# Copy everything and publish
COPY . .
RUN dotnet publish -c Release -o /app/publish

# ─── Runtime stage ───
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app

# Install SQLite native library (for free-tier deployments without SQL Server)
RUN apt-get update && apt-get install -y libsqlite3-0 && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Create data directory for SQLite
RUN mkdir -p /app/data

# Environment defaults for free deployment
ENV ASPNETCORE_URLS=http://+:8080
ENV FBR_NO_BROWSER=1
ENV USE_SQLITE=true
ENV SQLITE_PATH=/app/data/FbrInvoicing.db

EXPOSE 8080

ENTRYPOINT ["dotnet", "FbrInvoicing.dll"]
