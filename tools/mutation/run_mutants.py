#!/usr/bin/env python3
"""Repeatable Stage 5 mutation runner. Applies one production mutant at a time,
runs the C# suite (filter first, full suite on survivors) and the matching
Godot-headless suite for Hud/Input/Renderer, then reverts the file."""
from __future__ import annotations

import argparse, json, os, subprocess, sys, time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
GODOT = os.environ.get(
    "GODOT_EXE",
    str(Path.home() / "Godot/Godot_v4.8-stable_mono_linux_x86_64/Godot_v4.8-stable_mono_linux.x86_64"),
)
GODOT_SCENES = {
    "Hud": "res://Tests/Refactor/Hud/HudRefactorSuite.tscn",
    "Input": "res://Tests/Refactor/Input/InputRefactorSuite.tscn",
    "Renderer": "res://Tests/Refactor/Renderer/RendererRefactorSuite.tscn",
}
FILTER = {
    "Catalog": "Catalog", "Rng": "Rng", "Rules": "Rules", "Grid": "Grid",
    "Entities": "Entities", "Combat": "Combat", "Campaign": "Campaign",
    "Persistence": "Persistence", "Session": "Session", "Hud": "Hud",
    "Input": "Input", "Renderer": "Renderer", "Harness": "Harness",
}


def run(cmd, cwd=ROOT, timeout=600, env=None):
    merged = os.environ.copy()
    if env:
        merged.update(env)
    merged["PATH"] = str(Path.home() / ".dotnet") + os.pathsep + merged.get("PATH", "")
    merged["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
    merged["DOTNET_NOLOGO"] = "1"
    try:
        p = subprocess.run(cmd, cwd=cwd, capture_output=True, text=True, timeout=timeout, env=merged)
        return p.returncode, (p.stdout or "") + (p.stderr or "")
    except subprocess.TimeoutExpired as ex:
        out = (ex.stdout or "") + (ex.stderr or "")
        return 124, out + "\nTIMEOUT"


def load_mutants(paths):
    rows = []
    for path in paths:
        for line in Path(path).read_text(encoding="utf-8").splitlines():
            line = line.strip()
            if line and not line.startswith("#"):
                rows.append(json.loads(line))
    return rows


def verify(mutant):
    path = ROOT / mutant["file"]
    text = path.read_text(encoding="utf-8")
    count = text.count(mutant["old"])
    if count != 1:
        raise SystemExit(f"{mutant['id']}: old string occurs {count} times in {mutant['file']}")
    if mutant["old"] == mutant["new"]:
        raise SystemExit(f"{mutant['id']}: old equals new")


def apply(mutant):
    path = ROOT / mutant["file"]
    text = path.read_text(encoding="utf-8")
    path.write_text(text.replace(mutant["old"], mutant["new"], 1), encoding="utf-8")


def revert(mutant):
    subprocess.run(["git", "checkout", "--", mutant["file"]], cwd=ROOT, check=True)


def csharp_build(mutant=None):
    code, out = run(["dotnet", "build", "tests/VesperInquest.Tests/VesperInquest.Tests.csproj", "-v", "q"], timeout=180)
    if code != 0:
        return code, out
    # HarnessSupport.PlaytesterDll() execs bin/Debug without rebuilding when the
    # dll already exists, so Playtester mutants must rebuild that project here.
    if mutant and mutant["file"].startswith("src/VesperInquest.Playtester/"):
        c2, o2 = run(["dotnet", "build", "src/VesperInquest.Playtester/VesperInquest.Playtester.csproj", "-v", "q"], timeout=180)
        return c2, out + o2
    return code, out


def csharp_filter(sub):
    return run(
        ["dotnet", "run", "--project", "tests/VesperInquest.Tests", "--no-build", "--", "--filter", FILTER[sub]],
        timeout=180,
    )


def csharp_full():
    return run(["dotnet", "run", "--project", "tests/VesperInquest.Tests", "--no-build"], timeout=300)


def godot_build():
    return run(["dotnet", "build", "godot/VesperInquest.csproj", "-warnaserror", "-v", "q"], timeout=180)


def godot_suite(sub):
    return run([GODOT, "--headless", "--path", "godot", GODOT_SCENES[sub]], timeout=120)


def first_fail(output):
    for line in output.splitlines():
        if line.startswith("FAIL ") or "FAILED" in line or "error CS" in line:
            return line[:240]
    return output.strip().splitlines()[-1][:240] if output.strip() else "no output"


def run_one(mutant, log_dir: Path):
    rec = {"id": mutant["id"], "subsystem": mutant["subsystem"], "kind": mutant["kind"],
           "file": mutant["file"], "bugfix": mutant.get("bugfix", False)}
    apply(mutant)
    t0 = time.time()
    try:
        godot_file = mutant["file"].startswith("godot/")
        needs_godot = mutant["subsystem"] in GODOT_SCENES
        killed = False
        reasons = []

        if not godot_file:
            code, out = csharp_build(mutant)
            (log_dir / f"{mutant['id']}-csharp-build.log").write_text(out, encoding="utf-8")
            if code != 0:
                killed = True
                reasons.append("csharp-build: " + first_fail(out))
            else:
                code, out = csharp_filter(mutant["subsystem"])
                (log_dir / f"{mutant['id']}-csharp-filter.log").write_text(out, encoding="utf-8")
                if code != 0:
                    killed = True
                    reasons.append("csharp-filter: " + first_fail(out))
                else:
                    code, out = csharp_full()
                    (log_dir / f"{mutant['id']}-csharp-full.log").write_text(out, encoding="utf-8")
                    rec["full_suite"] = True
                    if code != 0:
                        killed = True
                        reasons.append("csharp-full: " + first_fail(out))
        else:
            code, out = csharp_build(mutant)
            (log_dir / f"{mutant['id']}-csharp-build.log").write_text(out, encoding="utf-8")
            if code == 0:
                code, out = csharp_filter(mutant["subsystem"])
                (log_dir / f"{mutant['id']}-csharp-filter.log").write_text(out, encoding="utf-8")
                if code != 0:
                    killed = True
                    reasons.append("csharp-filter: " + first_fail(out))
                else:
                    code, out = csharp_full()
                    (log_dir / f"{mutant['id']}-csharp-full.log").write_text(out, encoding="utf-8")
                    rec["full_suite"] = True
                    if code != 0:
                        killed = True
                        reasons.append("csharp-full: " + first_fail(out))

        if needs_godot:
            code, out = godot_build()
            (log_dir / f"{mutant['id']}-godot-build.log").write_text(out, encoding="utf-8")
            if code != 0:
                killed = True
                reasons.append("godot-build: " + first_fail(out))
            else:
                code, out = godot_suite(mutant["subsystem"])
                (log_dir / f"{mutant['id']}-godot.log").write_text(out, encoding="utf-8")
                if code != 0:
                    killed = True
                    reasons.append("godot-suite: " + first_fail(out))

        rec["result"] = "killed" if killed else "survived"
        rec["detail"] = "; ".join(reasons) if reasons else "all executed suites passed"
    finally:
        revert(mutant)
        rec["seconds"] = round(time.time() - t0, 1)
    return rec


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--catalog", nargs="+", default=sorted(str(p) for p in Path(__file__).parent.glob("mutants-*.jsonl")))
    ap.add_argument("--only", default="")
    ap.add_argument("--verify-only", action="store_true")
    ap.add_argument("--out", default=str(ROOT / "tools/mutation/results.jsonl"))
    args = ap.parse_args()
    mutants = load_mutants(args.catalog)
    if args.only:
        mutants = [m for m in mutants if m["id"] == args.only or m["subsystem"] == args.only]
    for m in mutants:
        verify(m)
    print(f"verified {len(mutants)} mutants", flush=True)
    if args.verify_only:
        return 0
    log_dir = Path("/tmp/mutation-logs")
    log_dir.mkdir(parents=True, exist_ok=True)
    out_path = Path(args.out)
    done = set()
    if out_path.exists():
        for line in out_path.read_text(encoding="utf-8").splitlines():
            if line.strip():
                done.add(json.loads(line)["id"])
    with out_path.open("a", encoding="utf-8") as fh:
        for m in mutants:
            if m["id"] in done:
                print(f"skip {m['id']}", flush=True)
                continue
            rec = run_one(m, log_dir)
            fh.write(json.dumps(rec) + "\n")
            fh.flush()
            print(f"{rec['id']} {rec['result']} {rec['seconds']}s {rec['detail']}", flush=True)
    dirty = subprocess.check_output(["git", "status", "--porcelain"], cwd=ROOT, text=True)
    if dirty.strip():
        print("WARNING: working tree dirty after run:\n" + dirty, file=sys.stderr)
        return 2
    return 0


if __name__ == "__main__":
    sys.exit(main())
