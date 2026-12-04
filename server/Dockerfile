# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# 先拷贝 csproj 以利用层缓存
COPY StarSailors.sln ./
COPY src/StarSailors.Shared/StarSailors.Shared.csproj src/StarSailors.Shared/
COPY src/StarSailors.Database/StarSailors.Database.csproj src/StarSailors.Database/
COPY src/StarSailors.Server/StarSailors.Server.csproj src/StarSailors.Server/
COPY src/StarSailors.Chat/StarSailors.Chat.csproj src/StarSailors.Chat/
RUN dotnet restore src/StarSailors.Server/StarSailors.Server.csproj

# 拷贝全部源码并发布
COPY . .
RUN dotnet publish src/StarSailors.Server/StarSailors.Server.csproj -c Release -o /app/publish /p:UseAppHost=false

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish ./

# HTTP (56727) 供反代/测试；443 由前置 Nginx 终结 TLS 后转发
EXPOSE 56727
ENV ASPNETCORE_URLS=http://0.0.0.0:56727
ENV ASPNETCORE_ENVIRONMENT=Production

ENTRYPOINT ["dotnet", "StarSailors.Server.dll"]
