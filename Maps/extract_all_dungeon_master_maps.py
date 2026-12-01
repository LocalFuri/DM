from __future__ import annotations

import json
import sys
from pathlib import Path
from typing import Any


# Always use the folder in which this script is stored.
SCRIPT_FOLDER = Path(__file__).resolve().parent
INPUT_FILE = SCRIPT_FOLDER / "DUNGEON.DAT"
OUTPUT_FOLDER = SCRIPT_FOLDER / "ExtractedMaps"


def json_safe(value: Any) -> Any:
    if value is None or isinstance(value, (str, int, float, bool)):
        return value

    if isinstance(value, bytes):
        return {"hex": value.hex(), "length": len(value)}

    if isinstance(value, dict):
        return {str(key): json_safe(item) for key, item in value.items()}

    if isinstance(value, (list, tuple, set)):
        return [json_safe(item) for item in value]

    if hasattr(value, "_asdict"):
        return json_safe(value._asdict())

    if hasattr(value, "__dict__"):
        return {
            key: json_safe(item)
            for key, item in vars(value).items()
            if not key.startswith("_")
        }

    return str(value)


def get_map_info(dungeon: Any, level: int) -> Any:
    if not hasattr(dungeon, "mapsinfo"):
        return None

    mapsinfo = dungeon.mapsinfo

    if isinstance(mapsinfo, dict):
        map_info = mapsinfo.get(str(level))

        if map_info is None:
            map_info = mapsinfo.get(level)

        return map_info

    try:
        return mapsinfo[level]
    except (IndexError, KeyError, TypeError):
        return None


def get_map_count(dungeon: Any) -> int:
    header = getattr(dungeon, "hdr", None)

    if header is not None:
        if isinstance(header, dict):
            value = header.get("MapCount")
            if isinstance(value, int) and value > 0:
                return value

        value = getattr(header, "MapCount", None)
        if isinstance(value, int) and value > 0:
            return value

    mapsinfo = getattr(dungeon, "mapsinfo", None)

    if isinstance(mapsinfo, dict):
        return len(mapsinfo)

    if isinstance(mapsinfo, (list, tuple)):
        return len(mapsinfo)

    raise RuntimeError("Could not determine the number of maps.")


def write_level_files(dungeon: Any, level: int) -> None:
    tile_grid = dungeon.tile_grid(level)
    located_things = dungeon.located_things(level)
    things_by_type = dungeon.things_on_level(level)
    champions = dungeon.champions_on_level(level)
    map_info = get_map_info(dungeon, level)

    result = {
        "source_file": str(INPUT_FILE),
        "source_size_bytes": INPUT_FILE.stat().st_size,
        "level": level,
        "header": json_safe(getattr(dungeon, "hdr", None)),
        "map_info": json_safe(map_info),
        "tile_grid": json_safe(tile_grid),
        "located_things": json_safe(located_things),
        "things_grouped_by_type": json_safe(things_by_type),
        "champions": json_safe(champions),
    }

    json_path = OUTPUT_FOLDER / f"DungeonMaster_Level{level:02d}.json"
    text_path = OUTPUT_FOLDER / f"DungeonMaster_Level{level:02d}.txt"

    json_path.write_text(
        json.dumps(result, indent=2, ensure_ascii=False),
        encoding="utf-8",
    )

    lines = [
        f"DUNGEON MASTER - LEVEL {level:02d}",
        "=" * 50,
        "",
        f"Source: {INPUT_FILE}",
        f"File size: {INPUT_FILE.stat().st_size} bytes",
        "",
        "MAP INFORMATION",
        "-" * 50,
        json.dumps(json_safe(map_info), indent=2, ensure_ascii=False),
        "",
        "CHAMPIONS",
        "-" * 50,
        json.dumps(json_safe(champions), indent=2, ensure_ascii=False),
        "",
        "LOCATED THINGS",
        "-" * 50,
        json.dumps(json_safe(located_things), indent=2, ensure_ascii=False),
        "",
        "THINGS GROUPED BY TYPE",
        "-" * 50,
        json.dumps(json_safe(things_by_type), indent=2, ensure_ascii=False),
        "",
        "TILE GRID",
        "-" * 50,
        json.dumps(json_safe(tile_grid), indent=2, ensure_ascii=False),
    ]

    text_path.write_text("\n".join(lines), encoding="utf-8")

    print(
        f"Level {level:02d}: "
        f"{len(located_things)} located things, "
        f"{len(champions)} champions"
    )
    print(f"  Created: {json_path.name}")
    print(f"  Created: {text_path.name}")


def main() -> None:
    print("Dungeon Master - extract all maps")
    print("---------------------------------")
    print(f"Script folder: {SCRIPT_FOLDER}")
    print(f"Input file:    {INPUT_FILE}")
    print(f"Output folder: {OUTPUT_FOLDER}")
    print()

    if not INPUT_FILE.exists():
        print("ERROR: DUNGEON.DAT was not found beside this script.")
        print()
        print("Put both files in the same folder:")
        print(f"  {INPUT_FILE.name}")
        print(f"  {Path(__file__).name}")
        input("\nPress Enter to close...")
        sys.exit(1)

    try:
        from dmcsb import open_dungeon
    except ImportError:
        print("ERROR: The dmcsb package is not installed.")
        print("Run:")
        print("  py -m pip install --upgrade dmcsb")
        input("\nPress Enter to close...")
        sys.exit(1)

    try:
        dungeon = open_dungeon(INPUT_FILE)
        map_count = get_map_count(dungeon)

        OUTPUT_FOLDER.mkdir(parents=True, exist_ok=True)

        print(f"Maps found: {map_count}")
        print()

        successful = 0
        failed: list[tuple[int, str]] = []

        for level in range(map_count):
            try:
                write_level_files(dungeon, level)
                successful += 1
            except Exception as error:
                message = f"{type(error).__name__}: {error}"
                failed.append((level, message))
                print(f"Level {level:02d}: ERROR - {message}")

        print()
        print("Extraction finished.")
        print(f"Successful maps: {successful}")
        print(f"Failed maps:     {len(failed)}")

        if failed:
            print()
            print("Failed levels:")
            for level, message in failed:
                print(f"  Level {level:02d}: {message}")

        print()
        print(f"Output folder: {OUTPUT_FOLDER}")

    except Exception as error:
        print("ERROR while reading DUNGEON.DAT:")
        print(type(error).__name__ + ": " + str(error))
        input("\nPress Enter to close...")
        sys.exit(1)

    input("\nPress Enter to close...")


if __name__ == "__main__":
    main()
