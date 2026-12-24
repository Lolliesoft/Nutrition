"""Check visible Dashboard controls using Android's accessibility tree."""

import argparse
import itertools
import re
import subprocess
import xml.etree.ElementTree as ET


def dashboard_nodes(xml):
    # Some Android images append a status message after the XML document.
    start, end = xml.find(b"<hierarchy"), xml.find(b"</hierarchy>")
    if start < 0 or end < start:
        raise ValueError("Android did not return a UI hierarchy")
    for node in ET.fromstring(xml[start:end + len(b"</hierarchy>")]).iter("node"):
        if node.get("package") != "com.lolliesoft.caloriecontext":
            continue
        name = node.get("resource-id", "").split("/")[-1]
        if name:
            yield name, node


def check_water_sheet(xml):
    """No underlying controls should be reachable with the water panel open."""
    visible = dict(dashboard_nodes(xml))
    if not any(name.startswith("WaterSheet") for name in visible):
        raise ValueError("Open the water adjustment panel first.")
    behind = [name for name, node in visible.items() if not name.startswith("WaterSheet")
              and (node.get("clickable") == "true" or node.get("focusable") == "true")]
    if behind:
        raise ValueError(f"Check actions behind the water panel: {', '.join(behind)}")


def visible_tiles(xml):
    controls = {}
    for name, node in dashboard_nodes(xml):
        if not re.fullmatch(r"DiaryGoal\d+", name):
            continue
        if name in controls or not node.get("content-desc", "").strip():
            raise ValueError(f"{name} has a duplicate ID or no accessibility description")
        bounds = tuple(map(int, re.findall(r"-?\d+", node.get("bounds", ""))))
        if len(bounds) != 4 or bounds[2] <= bounds[0] or bounds[3] <= bounds[1]:
            raise ValueError(f"{name} has empty bounds")
        controls[name] = bounds
    return controls


def verify(tiles, layout, count):
    if len(tiles) != count:
        raise ValueError(f"Found {len(tiles)} of {count} tiles. Show the full nutrient section and retry.")
    for (left, a), (right, b) in itertools.combinations(tiles.items(), 2):
        same_x = max(a[0], b[0]) < min(a[2], b[2])
        same_y = max(a[1], b[1]) < min(a[3], b[3])
        if same_x and same_y:
            raise ValueError(f"{left} overlaps {right}")
        if (layout == "stacked" and not same_x) or (layout == "columns" and not same_y):
            raise ValueError(f"{left} and {right} are not in the expected {layout} layout")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--adb", default="adb")
    parser.add_argument("--serial", required=True, help="Explicit Android test device serial")
    parser.add_argument("--layout", choices=["columns", "stacked", "water-sheet"], required=True)
    parser.add_argument("--count", type=int, choices=[2, 3], default=3)
    args = parser.parse_args()
    try:
        # The default dump also includes views excluded from screen-reader traversal.
        command = [args.adb, "-s", args.serial, "exec-out", "uiautomator", "dump"]
        if args.layout == "water-sheet":
            command.append("--compressed")
        xml = subprocess.check_output([*command, "/dev/tty"], timeout=45)
        if args.layout == "water-sheet":
            check_water_sheet(xml)
            print("Verified water panel isolation in the Android accessibility tree.")
            return
        verify(visible_tiles(xml), args.layout, args.count)
    except (ValueError, ET.ParseError, OSError, subprocess.SubprocessError) as error:
        parser.exit(1, f"Dashboard check failed. {error}\n")
    print(f"Verified {args.count} distinct, labelled nutrient tiles ({args.layout}).")


if __name__ == "__main__":
    main()
