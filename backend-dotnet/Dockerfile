FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

COPY src/TicketManager.Domain/TicketManager.Domain.csproj src/TicketManager.Domain/
COPY src/TicketManager.Application/TicketManager.Application.csproj src/TicketManager.Application/
COPY src/TicketManager.Infrastructure/TicketManager.Infrastructure.csproj src/TicketManager.Infrastructure/
COPY src/TicketManager.Api/TicketManager.Api.csproj src/TicketManager.Api/
RUN dotnet restore src/TicketManager.Api/TicketManager.Api.csproj

COPY . .
RUN dotnet publish src/TicketManager.Api/TicketManager.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "TicketManager.Api.dll"]