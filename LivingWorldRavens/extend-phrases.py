import argparse
from pathlib import Path
import re


def read_additions(source):
    additions = {}
    for line in source.read_text(encoding="utf-8").splitlines():
        if not line or line.startswith("#"):
            continue
        if line.startswith("[") and line.endswith("]"):
            key = line[1:-1]
            if key in additions:
                raise ValueError(f"Duplicate phrase category: {key}")
            additions[key] = []
            continue
        if ";" in line or len(line) > 400:
            raise ValueError(f"Invalid authored line: {line}")
        if key.startswith("Player ") and "%PLAYER_NAME%" not in line:
            raise ValueError(f"Missing player name in {key}: {line}")
        if key == "Server New Day Message" and not line.startswith("📅 **Day %DAY_NUMBER%**"):
            raise ValueError(f"Missing date marker in {line}")
        placeholders = set(re.findall(r"%([A-Z_]+)%", line))
        if placeholders - {"PLAYER_NAME", "WORLD_NAME", "DAY_NUMBER", "SHOUT"}:
            raise ValueError(f"Invalid placeholders in {line}")
        additions[key].append(line)
    return additions


def extend(source, additions):
    changed = set()
    lines = []
    for line in source.splitlines(keepends=True):
        key, separator, value = line.rstrip("\r\n").partition(" = ")
        if separator and key in additions:
            variants = value.split(";")
            merged = variants + [variant for variant in dict.fromkeys(additions[key]) if variant not in variants]
            previous_count = len(set(variants))
            print(f"{key}: {previous_count} to {len(merged)}")
            line = key + separator + ";".join(merged) + line[len(line.rstrip("\r\n")):]
            changed.add(key)
        lines.append(line)
    if changed != additions.keys():
        raise ValueError(f"Missing Connector categories: {additions.keys() - changed}")
    return "".join(lines)


def main():
    parser = argparse.ArgumentParser(description="Extend an existing Ravens phrase bank.")
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--additions", type=Path,
                        default=Path(__file__).with_name("Reference") / "RavenAuthoredAdditions.txt")
    args = parser.parse_args()
    if args.output.exists():
        parser.error(f"Output already exists: {args.output}")
    additions = read_additions(args.additions)
    result = extend(args.source.read_bytes().decode("utf-8-sig"), additions)
    args.output.write_bytes(result.encode("utf-8"))


if __name__ == "__main__":
    main()
