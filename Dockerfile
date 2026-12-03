# Image Docker de StudyLink (utile pour un serveur Linux, Render, Railway…)
#   docker build -t studylink .
#   docker run -p 8080:8080 -v studylink-data:/data studylink
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY StudyLink.Web.csproj .
RUN dotnet restore
COPY . .
RUN dotnet publish -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# La base SQLite est rangée dans /data pour survivre aux redémarrages (volume)
ENV ConnectionStrings__StudyLink="Data Source=/data/studylink.db"
ENV ASPNETCORE_HTTP_PORTS=8080
RUN mkdir -p /data && chown app /data
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "StudyLink.Web.dll"]
