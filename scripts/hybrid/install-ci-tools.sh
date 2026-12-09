#!/usr/bin/env bash
# Install the pinned Linux x64 CLI dependencies for the PDF integration job.
set -euo pipefail
root="${GITHUB_WORKSPACE:?}/var/dependencies/hybrid"
downloads="$root/downloads"
mkdir -p "$downloads" "$root/qpdf" "$root/jre"

fetch() {
    local name=$1 size=$2 sha=$3 url=$4
    curl --fail --silent --show-error --location --retry 2 --max-time 180 \
        --proto '=https' --proto-redir '=https' --max-filesize "$size" --output "$downloads/$name" "$url"
    [[ "$(wc -c < "$downloads/$name")" -eq "$size" ]]
    printf '%s  %s\n' "$sha" "$downloads/$name" | sha256sum --check --status
}

fetch qpdf.zip 4045728 03de273657212297dd27d1c7d827e30b181a96dac7f0ce8466f20b38455c1781 \
    https://github.com/qpdf/qpdf/releases/download/v12.4.3/qpdf-12.4.3-bin-linux-x86_64.zip
fetch jre.tar.gz 52190567 18f44fab9065217f3ba61d0eef8a7b5f3c3713aa7293001b0d4ac10ede3850f0 \
    https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.13.1%2B2/OpenJDK21U-jre_x64_linux_hotspot_21.0.13.1_2.tar.gz
fetch vera.zip 32971924 04415ef3f149526a3048b9889723e81320ddf013bd891bcc7f0f297f3eadcc23 \
    https://software.verapdf.org/releases/1.30/verapdf-greenfield-1.30.4-installer.zip
fetch srgb.icc 736 af4efe28f6d311799865f325ba39184a2e978b113ca74124d60af7de22b105f4 \
    https://raw.githubusercontent.com/saucecontrol/Compact-ICC-Profiles/bdd84663061bc4ae95ca70decff54f581e27f702/profiles/sRGB-v2-magic.icc

unzip -q "$downloads/qpdf.zip" -d "$root/qpdf"
tar --extract --gzip --no-same-owner --strip-components=1 --directory "$root/jre" --file "$downloads/jre.tar.gz"
unzip -p "$downloads/vera.zip" 'verapdf-greenfield-1.30.4/verapdf-izpack-installer-1.30.4.jar' > "$downloads/installer.jar"
python3 - "$root" <<'PY'
from pathlib import Path
import sys
import xml.etree.ElementTree as ET

root = Path(sys.argv[1])
config = ET.Element("AutomatedInstallation", langpack="eng")
def panel(name, identity):
    return ET.SubElement(config, "com.izforge.izpack.panels." + name, id=identity)
panel("htmlhello.HTMLHelloPanel", "welcome")
target = panel("target.TargetPanel", "install_dir")
ET.SubElement(target, "installpath").text = str(root / "verapdf")
packs = panel("packs.PacksPanel", "sdk_pack_select")
for index, name in enumerate(["veraPDF GUI", "veraPDF CLI", "veraPDF Documentation", "veraPDF Sample Plugins"]):
    ET.SubElement(packs, "pack", index=str(index), name=name, selected="true" if index == 1 else "false")
panel("install.InstallPanel", "install")
panel("finish.FinishPanel", "finish")
ET.ElementTree(config).write(root / "downloads/install.xml", encoding="utf-8", xml_declaration=True)
PY
"$root/jre/bin/java" -Djava.awt.headless=true -jar "$downloads/installer.jar" "$downloads/install.xml"
