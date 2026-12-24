"""Compare a Playtester auto-transcript against the committed golden file.

Runs:
    dotnet run --project src/Lanternfall.Playtester -- --auto-transcript --seed 42 --cases 3

and diffs stdout against tests/golden/emberreach_seed42_cases3.txt.
Exit 0 on a byte-identical match; exit 1 with a unified diff otherwise.
"""
from __future__ import annotations

import argparse
import difflib
import pathlib
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
GOLDEN = ROOT / "tests" / "golden" / "emberreach_seed42_cases3.txt"
PLAYTESTER = ROOT / "src" / "Lanternfall.Playtester" / "Lanternfall.Playtester.csproj"


def _run_playtester(seed: int, cases: int) -> bytes:
    command = [
        "dotnet",
        "run",
        "--project",
        str(PLAYTESTER),
        "--",
        "--auto-transcript",
        "--seed",
        str(seed),
        "--cases",
        str(cases),
    ]
    completed = subprocess.run(command, cwd=ROOT, check=False, capture_output=True)
    if completed.returncode != 0:
        sys.stderr.buffer.write(completed.stderr)
        sys.stderr.write(f"playtester exited {completed.returncode}\n")
        raise SystemExit(completed.returncode or 1)
    return completed.stdout


def _report_diff(expected: bytes, actual: bytes) -> None:
    expected_text = expected.decode("utf-8").splitlines(keepends=True)
    actual_text = actual.decode("utf-8", errors="replace").splitlines(keepends=True)
    diff = difflib.unified_diff(
        expected_text,
        actual_text,
        fromfile=str(GOLDEN.relative_to(ROOT)),
        tofile="playtester-stdout",
    )
    sys.stderr.writelines(diff)
    if b"\r" in actual:
        sys.stderr.write("actual transcript contains CR bytes; expected LF-only output\n")
    if b"\r" in expected:
        sys.stderr.write("golden transcript contains CR bytes; expected LF-only file\n")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--seed", type=int, default=42)
    parser.add_argument("--cases", type=int, default=3)
    parser.add_argument(
        "--write",
        action="store_true",
        help="overwrite the golden file with the current transcript (gameplay changes only)",
    )
    args = parser.parse_args()

    actual = _run_playtester(args.seed, args.cases)
    if b"\r" in actual:
        sys.stderr.write("playtester transcript is not LF-only\n")
        return 1

    if args.write:
        GOLDEN.parent.mkdir(parents=True, exist_ok=True)
        GOLDEN.write_bytes(actual)
        print(f"wrote {GOLDEN.relative_to(ROOT)} ({len(actual)} bytes)")
        return 0

    if not GOLDEN.is_file():
        sys.stderr.write(f"missing golden transcript: {GOLDEN.relative_to(ROOT)}\n")
        return 1

    expected = GOLDEN.read_bytes()
    if expected == actual:
        print(f"golden transcript ok ({GOLDEN.relative_to(ROOT)})")
        return 0

    sys.stderr.write("golden transcript mismatch\n")
    _report_diff(expected, actual)
    sys.stderr.write(
        "Update tests/golden/emberreach_seed42_cases3.txt only for deliberate "
        "gameplay changes, never during a refactor.\n"
    )
    return 1


if __name__ == "__main__":
    raise SystemExit(main())
