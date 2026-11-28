FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY KeyFlare.csproj Version.txt ./
RUN dotnet restore
COPY . ./
ARG SOURCE_REVISION_ID
RUN dotnet publish -c Release --no-restore --self-contained false -o /publish -p:SourceRevisionId="$SOURCE_REVISION_ID"

FROM mcr.microsoft.com/dotnet/aspnet:11.0
LABEL org.opencontainers.image.source="https://github.com/MopeLab/KeyFlare"
WORKDIR /app
COPY --from=build /publish/ ./
RUN mkdir -p App_Data && chown "$APP_UID" App_Data
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "KeyFlare.dll"]
