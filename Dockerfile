FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ShopApi.sln ./
COPY src/ShopApi/ShopApi.csproj src/ShopApi/
RUN dotnet restore src/ShopApi/ShopApi.csproj

COPY src/ShopApi/ src/ShopApi/
RUN dotnet publish src/ShopApi/ShopApi.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .
USER app
ENTRYPOINT ["dotnet", "ShopApi.dll"]
