# Stage 1: publish for Alpine (linux-musl-x64)
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src
COPY JoinFS/JoinFS.csproj JoinFS/
COPY JoinFS.Messages/JoinFS.Messages.csproj JoinFS.Messages/
COPY JoinFS.Fsd/JoinFS.Fsd.csproj JoinFS.Fsd/
COPY JoinFS.Crypto/JoinFS.Crypto.csproj JoinFS.Crypto/
COPY JoinFS.Recording.Format/JoinFS.Recording.Format.csproj JoinFS.Recording.Format/
COPY JoinFS.Recording/JoinFS.Recording.csproj JoinFS.Recording/
# The CONSOLE configuration pins PlatformTarget to ARM64; override it so the RID decides.
RUN dotnet restore JoinFS/JoinFS.csproj -r linux-musl-x64 /p:configuration=CONSOLE /p:PlatformTarget=AnyCPU
COPY . .
RUN dotnet publish JoinFS/JoinFS.csproj \
		-r linux-musl-x64 \
        /p:configuration=CONSOLE \
        /p:PlatformTarget=x64 \
        --self-contained false \
        --no-restore \
        -o /app/publish \
    && rm -rf \
			   /app/publish/de  /app/publish/es /app/publish/fr \
               /app/publish/it /app/publish/ko /app/publish/nl \
               /app/publish/pt /app/publish/ru \
               /app/publish/AIModel \
               /app/publish/*.pdb \
               /app/publish/Old-Readme.txt

# Stage 2: Alpine runtime
FROM mcr.microsoft.com/dotnet/runtime:10.0-alpine
EXPOSE 6112
# The storage folder (LocalApplicationData, $HOME/.local/share as root) holds the node key; keep it
# across container re-creation. Name the volume on `docker run` (see the README).
VOLUME /root/.local/share
WORKDIR /JoinFS-CONSOLE
COPY --from=build /app/publish .
RUN mv JoinFS-CONSOLE JoinFS
RUN apk upgrade --no-cache
ENTRYPOINT ["dotnet", "JoinFS-CONSOLE.dll"]
