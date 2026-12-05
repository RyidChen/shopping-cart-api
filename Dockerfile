FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY ShoppingCart.Api.csproj ./
RUN dotnet restore ShoppingCart.Api.csproj
COPY . ./
RUN dotnet publish ShoppingCart.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish ./
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
USER app
# Render 會提供 PORT；本機 docker run 沒有設定時，使用 8080。
ENTRYPOINT ["sh", "-c", "exec dotnet ShoppingCart.Api.dll --urls http://0.0.0.0:${PORT:-8080}"]
