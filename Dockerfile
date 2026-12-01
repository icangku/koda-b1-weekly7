# dotnet restore & build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

# directory
WORKDIR /src

# copy file .csproj each layer
COPY ["src/Ewallet.Api/Ewallet.Api.csproj", "src/Ewallet.Api/"]
COPY ["src/Ewallet.Application/Ewallet.Application.csproj", "src/Ewallet.Application/"]
COPY ["src/Ewallet.Domain/Ewallet.Domain.csproj", "src/Ewallet.Domain/"]
COPY ["src/Ewallet.Infrastructure/Ewallet.Infrastructure.csproj", "src/Ewallet.Infrastructure/"]

# run
RUN dotnet restore "src/Ewallet.Api/Ewallet.Api.csproj"

COPY src/ ./src/

# publish dotnet
RUN dotnet publish "src/Ewallet.Api/Ewallet.Api.csproj" -c Release -o /app/publish/ --no-restore

# 2. Runtime App
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

# Menentukan port yg digunakan ASP.NET CORE
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

# Menjalankan aplikasi sebagai non-root user
USER $APP_UID
# Container akan menentukan dan menjalankan
ENTRYPOINT ["dotnet", "Ewallet.Api.dll"]