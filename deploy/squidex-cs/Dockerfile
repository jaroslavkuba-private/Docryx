# Squidex with a Czech admin UI.
#
# Takes the official Squidex sources in the version used by docker-compose.yml,
# adds Czech (frontend_cs.json and backend_cs.json from this folder) and rebuilds
# only the server. The web UI (Angular) is not rebuilt: it comes ready-made from the
# official image, only "Čeština" is added to its language menu.
#
# Building and running: see README.md in this folder.

ARG SQUIDEX_VERSION=7.24.0

# --- 1. Build the server with Czech embedded -----------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG SQUIDEX_VERSION

RUN git clone --quiet --depth 1 --branch ${SQUIDEX_VERSION} https://github.com/Squidex/squidex.git /squidex
WORKDIR /squidex

# Less memory: no server GC and no parallel build (otherwise dotnet can take more than
# 10 GB on a machine with many cores and Docker Desktop crashes).
ENV DOTNET_gcServer=0 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    MSBUILDDISABLENODEREUSE=1

# Restore NuGet packages in a separate layer, so a translation change does not download them again.
RUN dotnet restore backend/src/Squidex/Squidex.csproj --disable-parallel -m:1 \
 && dotnet restore backend/i18n/translator/Squidex.Translator/Squidex.Translator.csproj --disable-parallel -m:1

# Add the "cs" language in three places: the server's language list, the translator and the embedded admin texts.
RUN sed -i 's/"fr", "de" }/"fr", "de", "cs" }/' \
        backend/src/Squidex/Config/Web/WebExtensions.cs \
        backend/i18n/translator/Squidex.Translator/Commands.cs \
 && sed -i 's#^\(.*\)frontend_de\.json\(.*\)frontend_de\.json\(.*\)$#&\n\1frontend_cs.json\2frontend_cs.json\3#' \
        backend/src/Squidex/Squidex.csproj \
 && grep -q '"cs" }' backend/src/Squidex/Config/Web/WebExtensions.cs \
 && grep -q '"cs" }' backend/i18n/translator/Squidex.Translator/Commands.cs \
 && grep -q 'frontend_cs.json' backend/src/Squidex/Squidex.csproj

# The Czech translation from this folder.
COPY frontend_cs.json backend/i18n/source/frontend_cs.json
COPY backend_cs.json backend/i18n/source/backend_cs.json

# The Squidex translator turns them into the files embedded in the server
# (backend/i18n/frontend_cs.json and backend/src/Squidex.Shared/Texts.cs.resx).
RUN cd backend/i18n/translator/Squidex.Translator \
 && dotnet run --no-restore -- translate gen-frontend /squidex \
 && dotnet run --no-restore -- translate gen-backend /squidex \
 && test -s /squidex/backend/src/Squidex.Shared/Texts.cs.resx

RUN dotnet publish backend/src/Squidex/Squidex.csproj --no-restore --configuration Release \
        --output /build -p:version=${SQUIDEX_VERSION} -m:1

# --- 2. Final image: official Squidex + the rebuilt server ----------------------------
FROM squidex/squidex:${SQUIDEX_VERSION}

COPY --from=build /build/ /app/

# "Čeština" entry in the profile menu (Language). Without it Czech is still used
# automatically when the browser's preferred language is Czech.
RUN set -e; \
    file=$(grep -l '{iso2Code:"de",localName:"Deutsch"}' /app/wwwroot/build/*.js); \
    sed -i 's/{iso2Code:"de",localName:"Deutsch"}/{iso2Code:"de",localName:"Deutsch"},{iso2Code:"cs",localName:"\\u010Ce\\u0161tina"}/' $file; \
    grep -q 'iso2Code:"cs"' $file
