# Serve a Web e os Workers: docker build --build-arg PROJECT=AIMediaNetwork.Web -f infrastructure/dotnet.Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /app
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src ./src
RUN dotnet publish "src/$PROJECT/$PROJECT.csproj" -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG PROJECT
WORKDIR /app
COPY --from=build /out .
# O mesmo utilizador (1654) existe na imagem de media, porque as duas escrevem no volume de ficheiros.
RUN mkdir -p /data/storage /data/keys && chown -R 1654:1654 /data
USER 1654
ENV PROJECT_DLL=$PROJECT.dll Storage__Root=/data/storage Security__KeysPath=/data/keys ASPNETCORE_HTTP_PORTS=8080
CMD ["sh", "-c", "exec dotnet $PROJECT_DLL"]
