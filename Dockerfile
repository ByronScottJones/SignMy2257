FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /source
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/SignMy2257.Core/SignMy2257.Core.csproj src/SignMy2257.Core/
COPY src/SignMy2257.Infrastructure/SignMy2257.Infrastructure.csproj src/SignMy2257.Infrastructure/
COPY src/SignMy2257.Web/SignMy2257.Web.csproj src/SignMy2257.Web/
RUN dotnet restore src/SignMy2257.Web -a "$TARGETARCH"
COPY src/ src/
RUN dotnet publish src/SignMy2257.Web -c Release -a "$TARGETARCH" --no-restore --self-contained false -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
RUN mkdir /data && chown "$APP_UID" /data
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    SignMy2257__DataPath=/data \
    DOTNET_hostBuilder__reloadConfigOnChange=false
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "signmy2257.dll"]
