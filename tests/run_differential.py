"""Run Python and C# differential dumps and assert identical fields."""
from __future__ import annotations

import json
import pathlib
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]


def _run(command: list[str]) -> str:
    completed = subprocess.run(command, cwd=ROOT, check=True, capture_output=True, text=True)
    return completed.stdout.strip().splitlines()[-1]


def main() -> int:
    python_dump = json.loads(_run([sys.executable, "-m", "prototype.differential"]))
    csharp_dump = json.loads(_run([
        "dotnet", "run", "--project", str(ROOT / "tests" / "Lanternfall.Tests"),
        "--", "--differential-dump",
    ]))
    if python_dump != csharp_dump:
        print("differential mismatch", file=sys.stderr)
        print("python:", json.dumps(python_dump, indent=2, sort_keys=True), file=sys.stderr)
        print("csharp:", json.dumps(csharp_dump, indent=2, sort_keys=True), file=sys.stderr)
        return 1
    print("differential parity ok")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
