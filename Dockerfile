# ==============================================================================
# Stage 1: Build & Publish CafeServer (.NET 10)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy csproj files first for optimal Docker layer caching
COPY CafeShared/CafeShared.csproj CafeShared/
COPY CafeServer/CafeServer.csproj CafeServer/
RUN dotnet restore CafeServer/CafeServer.csproj

# Copy source code and publish Release build (xóa các native runtime không dùng trên Linux để giảm >150MB image)
COPY CafeShared/ CafeShared/
COPY CafeServer/ CafeServer/
RUN dotnet publish CafeServer/CafeServer.csproj -c Release -o /app/publish /p:UseAppHost=false \
    && rm -rf /app/publish/runtimes/android /app/publish/runtimes/ios /app/publish/runtimes/osx* /app/publish/runtimes/win*

# ==============================================================================
# Stage 2: Minimal Linux ASP.NET Core Runtime
# ==============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Cài tzdata, curl & libgomp1 (giờ Việt Nam GMT+7, Docker HEALTHCHECK và ONNX Runtime nhận diện khuôn mặt AI)
USER root
RUN apt-get update \
    && apt-get install -y --no-install-recommends tzdata curl libgomp1 \
    && rm -rf /var/lib/apt/lists/*

ENV TZ=Asia/Ho_Chi_Minh
ENV ASPNETCORE_ENVIRONMENT=Production
ENV PORT=8080

COPY --from=build /app/publish ./

# Chạy dưới quyền non-root mặc định của .NET container để tăng bảo mật
USER app
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=25s --retries=3 \
    CMD curl -fsS "http://localhost:${PORT:-8080}/health" || exit 1

ENTRYPOINT ["dotnet", "CafeServer.dll"]
