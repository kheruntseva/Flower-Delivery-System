FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish FlowerDelivery.Server/FlowerDelivery.Server.csproj -c Release -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /publish .
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "FlowerDelivery.Server.dll"]
