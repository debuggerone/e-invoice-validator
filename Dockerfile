FROM mcr.microsoft.com/dotnet/sdk:10.0.405@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS build
WORKDIR /src
ENV NUGET_PACKAGES=/src/var/nuget
COPY . .
RUN dotnet publish src/EInvoice.Api/EInvoice.Api.csproj -c Release -o /out /p:UseAppHost=false
RUN dotnet publish src/EInvoice.Validation.Worker/EInvoice.Validation.Worker.csproj -c Release -o /worker /p:UseAppHost=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7
WORKDIR /app
COPY --from=build /out/ ./
COPY --from=build /worker/ /worker/
COPY LICENSE NOTICE ./
COPY docs/licensing.md ./licenses/third-party.md
ENV EINVOICE_VALIDATION_WORKER=/worker/EInvoice.Validation.Worker
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "EInvoice.Api.dll"]
