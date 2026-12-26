"""Compile each README example against just the package a reader is told to install."""
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile


def prepare(archive_path: Path, root: Path) -> list[str]:
    with ZipFile(archive_path) as archive:
        manifest, = (name for name in archive.namelist() if name.endswith(".nuspec"))
        metadata = ET.fromstring(archive.read(manifest)).find("{*}metadata")
        package = metadata.findtext("{*}id")
        version = metadata.findtext("{*}version")
        markdown = archive.read(metadata.findtext("{*}readme")).decode("utf-8")
    if not re.fullmatch(r"[a-zA-Z0-9._-]+", package) or not re.fullmatch(r"[a-zA-Z0-9.+-]+", version):
        raise ValueError(f"Unexpected package identity in {archive_path}")
    samples = re.findall(r"^```csharp\r?\n(.+?)^```\s*$", markdown, re.M | re.S)
    if not samples:
        raise ValueError(f"Missing C# example for {package}")
    projects = []
    for index, code in enumerate(samples, 1):
        name = f"Readme.{package}.{index}"
        directory = root / name
        directory.mkdir()
        (directory / "Program.cs").write_text(code, encoding="utf-8")
        project = directory / f"{name}.csproj"
        project.write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <!-- Some samples define a method for the host to call. -->
    <NoWarn>$(NoWarn);CS8321</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="{package}" Version="[{version}]" />
  </ItemGroup>
</Project>""", encoding="utf-8")
        projects.append(f'  <Project Path="{project.relative_to(root)}" />')
    print(f"{package}: {len(samples)} example(s)", flush=True)
    return projects


def main(feed: Path) -> None:
    with tempfile.TemporaryDirectory(prefix="readme-consumers-") as work:
        root = Path(work)
        entries = [item for path in sorted(feed.glob("*.nupkg")) for item in prepare(path, root)]
        if not entries:
            raise ValueError("No NuGet packages found")
        solution = root / "Examples.slnx"
        solution.write_text("\n".join(["<Solution>", *entries, "</Solution>"]), encoding="utf-8")
        # Dependencies have already been restored by the package job. The only
        # additional feed is the local directory of newly packed libraries.
        subprocess.run(["dotnet", "build", solution.name, "--source", str(feed.resolve()),
                        "-c", "Release", "--nologo", "-v:q"], cwd=root, check=True)


if __name__ == "__main__":
    main(Path(sys.argv[1]))
