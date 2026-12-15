#!/usr/bin/env bash
# Compile real consumers twice, then run unchanged old IL with the new runtime graph.
set -euo pipefail
root="$PWD/var/ci"
for side in compat-packages packages; do
  version=$1
  if [[ $side == packages ]]; then version=$2; fi
  export NUGET_PACKAGES="$root/upgrades/$side/cache"
  for tfm in net10.0 net11.0; do
    for source in tests/PackageConsumer tests/PackageConsumer.Modular/Core tests/PackageConsumer.Modular/Erp; do
      name=${source##*/}
      work="$root/upgrades/$side/$tfm/$name"
      mkdir -p "$work"
      cp "$source/$name.csproj" "$source/Program.cs" "$work/"
      cat > "$work/NuGet.Config" <<CONFIG
<configuration>
  <packageSources><clear/><add key="release" value="$root/$side"/><add key="nuget" value="https://api.nuget.org/v3/index.json"/></packageSources>
  <packageSourceMapping>
    <packageSource key="release"><package pattern="EInvoice.*"/><package pattern="Peppol.*"/></packageSource>
    <packageSource key="nuget"><package pattern="*"/></packageSource>
  </packageSourceMapping>
</configuration>
CONFIG
      echo "Consumer $name on $tfm with $version"
      # Publish's implicit restore can select the project default (net10.0).
      # Pass the same explicit TFM to both stages of the upgrade.
      options=("-p:TargetFramework=$tfm" "-p:PackageVersion=$version" "-p:UseAppHost=false")
      dotnet restore "$work/$name.csproj" --configfile "$work/NuGet.Config" "${options[@]}"
      dotnet publish "$work/$name.csproj" --no-restore -c Release -o "$work/app" "${options[@]}"
      dotnet "$work/app/$name.dll"
      if [[ $side == packages ]]; then
        echo "Running unchanged $1 consumer on $2"
        cp "$root/upgrades/compat-packages/$tfm/$name/app/$name.dll" "$work/app/"
        dotnet "$work/app/$name.dll"
      fi
    done
  done
done
