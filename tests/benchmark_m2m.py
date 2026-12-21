"""Offline CPU checks on synthetic fixtures. Uses the same worker as the test bundle."""

import ctypes
import json
import math
import random
import runpy
import statistics
import subprocess
import sys
from pathlib import Path
from time import perf_counter


ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / "artifacts/benchmarks/bilingual"
RUNTIME = WORK / "translation-runtime"
SCRIPT = ROOT / "tools/translate-m2m.py"
WORKER = runpy.run_path(str(SCRIPT))


def run_worker(lines, script=SCRIPT, runtime=RUNTIME):
    proc = subprocess.run(
        [str(runtime / "python.exe"), "-B", "-X", "utf8", str(script)],
        cwd=runtime, input=json.dumps(lines).encode(), capture_output=True, timeout=60, check=True,
    )
    return json.loads(proc.stdout)


def verify_bundle(directory):
    # Use the same deduplication as the WPF client and the files from the unpacked zip.
    report = json.loads((ROOT / "docs/benchmarks/2026-12-16-m2m.json").read_text(encoding="utf-8"))
    for label, filename in (("rows", "recognized.json"), ("frames", "frames.json")):
        measured = json.loads((WORK / filename).read_text(encoding="utf-8-sig"))
        for entry, previous in zip(measured, report[label], strict=True):
            assert all(previous[key] == value for key, value in entry.items()), entry
    for group in ("EN", "JA", "MX", "frames"):
        rows = report["frames"] if group == "frames" else [
            r for r in report["rows"] if r["id"].startswith(group)]
        unique = list(dict.fromkeys(r["text"] for r in rows if r["text"]))
        outputs = run_worker(unique, directory / "tools/translate.py", directory / "translation-runtime")
        by_source = dict(zip(unique, outputs, strict=True))
        for row in rows:
            source = row["text"]
            assert by_source.get(source, "") == (row["display"] or source), row
        print(group, len(rows), "labels consistent with saved results")


def peak_working_set():
    class Memory(ctypes.Structure):
        _fields_ = [("cb", ctypes.c_uint32), ("faults", ctypes.c_uint32),
                    ("peak", ctypes.c_size_t), ("rest", ctypes.c_size_t * 7)]

    counters = Memory()
    counters.cb = ctypes.sizeof(counters)
    handle = ctypes.c_void_p(-1)  # Current process
    if not ctypes.windll.psapi.GetProcessMemoryInfo(handle, ctypes.byref(counters), counters.cb):
        raise ctypes.WinError()
    return round(counters.peak / 2**20, 1)


def main():
    check_guards()
    rows = json.loads((WORK / "recognized.json").read_text(encoding="utf-8-sig"))
    assert len(rows) == 32 and len({r["id"] for r in rows}) == 32
    # Measure the production wire format separately. Include the launch and JSON cost.
    start = perf_counter()
    trial = run_worker([r["text"] for r in rows])
    batch_ms = round(1000 * (perf_counter() - start), 2)
    assert len(trial) == len(rows)
    for row, rendered in zip(rows, trial, strict=True):
        row["route"] = WORKER["source_language"](row["text"])
        row["display"] = rendered if rendered != row["text"] else None
        if row["id"] in {"MX03", "MX04", "MX05", "MX06", "MX07"}:
            assert row["display"] is None, row
    frames = json.loads((WORK / "frames.json").read_text(encoding="utf-8-sig"))
    assert len(frames) == 6 and all(frame["located"] for frame in frames)
    for frame, rendered in zip(frames, run_worker([f["text"] for f in frames]), strict=True):
        frame["route"] = WORKER["source_language"](frame["text"])
        frame["display"] = rendered if rendered != frame["text"] else None
    assert all(frame["display"] is None for frame in frames[-2:])

    # No manual translations or context. Keep raw, unguarded outputs for scoring.
    pure = [r for r in rows if r["id"][:2] in {"EN", "JA"}]
    assert len(pure) == 24
    start = perf_counter()
    model = WORKER["BilingualModel"](RUNTIME / "model")
    load_ms = round(1000 * (perf_counter() - start), 2)
    randomizer = random.Random(20261215)
    timings = []
    for round_no in range(1, 4):
        randomizer.shuffle(pure)
        for row in pure:
            lang = row["id"][:2].lower()
            assert row["route"] == lang, row
            start = perf_counter()
            translated, = model.translate([(lang, row["expected"])])
            elapsed = round(1000 * (perf_counter() - start), 3)
            assert row.setdefault("raw", translated) == translated, row
            timings.append({"round": round_no, "id": row["id"], "ms": elapsed})
    result = {"worker_batch_ms": batch_ms, "load_ms": load_ms, "frames": frames,
              "peak_mib": peak_working_set(), "compute": model.engine.compute_type,
              "rows": rows, "requests": timings}
    (WORK / "measured.json").write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    for lang in ("EN", "JA"):
        times = sorted(t["ms"] for t in timings if t["id"].startswith(lang))
        print(lang, "n", len(times), "median", statistics.median(times), "p95", times[math.ceil(.95 * len(times)) - 1])
    print("Load ms", load_ms, "bundle batch ms", batch_ms, "peak MiB", result["peak_mib"])


def check_guards():
    language = WORKER["source_language"]
    for source in ("保存", "無料", "Wi-Fi，已连接", "https://example.net/", "Ctrl+S",
                   "0x80070005", "return value;", "const name = 'ゲーム';", "config.yaml"):
        assert language(source) is None, source
    assert language("再起動してください。") == "ja"
    assert language("Save all changes") == "en"
    safe = WORKER["safe_translation"]
    for source, invalid in [
        ("Read config.yaml", "读取 config.txt"), ("Error 0x123", "错误 0x124"),
        ("Please wait 5 minutes.", "请等待 50 分钟。"), ("Press Ctrl+S", "按 Ctrl+D"),
        ("See https://example.net/x", "见 https://example.net/y"), ("Hello", "Hello"),
        ("先へ進む", "前へ進む")
    ]:
        assert safe(source, invalid) == source
    assert safe("Change subtitle size", "改變字幕大小") == "改变字幕大小"
    assert safe("Press Ctrl+S", "按 Ctrl + S") == "按 Ctrl+S"


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "--verify-bundle":
        verify_bundle(Path(sys.argv[2]).resolve())
    else:
        main()
