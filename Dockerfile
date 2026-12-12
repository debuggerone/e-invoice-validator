FROM mcr.microsoft.com/dotnet/sdk:11.0.101@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d AS build
WORKDIR /src
ENV NUGET_PACKAGES=/src/var/nuget
COPY . .
RUN dotnet publish src/EInvoice.Api/EInvoice.Api.csproj -c Release -o /out /p:UseAppHost=false
RUN dotnet publish src/EInvoice.Validation.Worker/EInvoice.Validation.Worker.csproj -c Release -o /worker /p:UseAppHost=true

FROM python:3.13-slim@sha256:168d3a5d10f2152f8e8d77b6843ac82c22a846cfefeef7afdf9aa630404e82a7 AS notices
ENV NUGET_PACKAGES=/src/var/nuget
RUN --mount=from=build,source=/src,target=/src,ro --mount=from=build,source=/out,target=/out,ro --mount=from=build,source=/worker,target=/worker,ro python3 /src/scripts/inventory-nuget-licenses.py --publish /out --publish /worker --notices /licenses

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7
LABEL org.opencontainers.image.licenses="AGPL-3.0-only"
WORKDIR /app
COPY --from=build /out/ ./
COPY --from=build /worker/ /worker/
COPY --from=notices /licenses/ ./licenses/
COPY LICENSE NOTICE COMMERCIAL-LICENSING.md ./
COPY docs/licensing.md ./licenses/third-party.md
COPY scripts/docker/qpdf /usr/local/bin/einvoice-qpdf
ENV EINVOICE_VALIDATION_WORKER=/worker/EInvoice.Validation.Worker
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "EInvoice.Api.dll"]
