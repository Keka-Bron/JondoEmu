"""Build and package the BotManager server mod and its matching launcher DLL."""

import argparse
from pathlib import Path
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZIP_DEFLATED, ZipFile


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--client", type=Path, required=True, help="Dofus root with generated MelonLoader assemblies")
    parser.add_argument("--dotnet", default="dotnet", help="Path to the .NET SDK executable")
    parser.add_argument("--output", type=Path, required=True, help="Destination ZIP path")
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[2]
    sources = root / "ModSources"
    for name, options in (
        ("BotManager", [f"-p:DofusClientDir={args.client.resolve()}"]),
        ("BotManager.Server", []),
    ):
        subprocess.run([args.dotnet, "build", str(sources / name), "-c", "Release", *options], check=True)

    args.output.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=args.output.parent) as directory:
        archive_path = Path(directory) / args.output.name
        with ZipFile(archive_path, "w", compression=ZIP_DEFLATED) as archive:
            package = "mods/bot-manager"
            archive.write(sources / "BotManager.Server/manifest.json", f"{package}/manifest.json")
            archive.write(sources / "BotManager.Server/bin/Release/net10.0/BotManager.Server.dll", f"{package}/BotManager.Server.dll")
            archive.write(sources / "BotManager/bin/Release/net6.0/BotManager.dll", f"{package}/BotManager.dll")
            archive.write(sources / "BotManager/README.md", "README.md")
        archive_path.replace(args.output)


if __name__ == "__main__":
    main()
