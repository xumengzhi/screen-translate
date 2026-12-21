"""Local-only Hy-MT benchmark. Inputs are fixed fixtures, never desktop text."""

import argparse
import ctypes
import hashlib
import http.client
import json
import math
import os
from pathlib import Path
import random
import secrets
import socket
import statistics
import subprocess
import time


ROOT = Path(__file__).resolve().parents[1]
LAB = ROOT / "artifacts/benchmarks"
SERVER = LAB / "hymt3/cpu-b13332/llama-server.exe"
SHA256 = {
    2: "dc5f44fcf1fa496ee7ad725982c0c8c553a4de00259b53af84c4b89fb0c06699",
    3: "bae6e591103654ff43ef0de7d1492f6e6df1f955505f6bb2cc52e86fc399a942",
}
SAMPLING = dict(temperature=0.7, top_p=0.6, top_k=20, repeat_penalty=1.05,
                seed=20261215, max_tokens=128, stream=False, cache_prompt=False)


def cases():
    samples = []
    for line in (ROOT / "docs/testing/TRANSLATION-INPUTS.md").read_text(encoding="utf-8-sig").splitlines():
        if line.startswith(("| EN", "| JA")):
            key, text, context = (field.strip() for field in line.split("|")[1:4])
            samples.append((key, text, ""))
            if context:
                samples.append((key, text, context))
    assert len(samples) == 35
    random.Random(20261215).shuffle(samples)
    extra = json.loads((ROOT / "tests/translation_holdout_02.json").read_text(encoding="utf-8-sig"))
    assert len(extra) == 12
    samples.extend((r["id"], r["source"], r["previous"]) for r in extra)
    samples.extend([("JP01", "夜が明けたら、港で会おう。", ""), ("JP02", "えっ、もう行くの？", ""),
                    ("JP03", "字幕の大きさを変える", "")])
    return samples


def prompt(text, context):
    if context:
        return f"【背景信息】\n{context}\n\n请结合背景信息将以下文本翻译为简体中文。\n\n【待翻译文本】\n{text}"
    return f"将以下文本翻译为简体中文，注意只需要输出翻译后的结果，不要额外解释：\n\n{text}"


def memory(process):
    class Counters(ctypes.Structure):
        _fields_ = [("cb", ctypes.c_uint32), ("faults", ctypes.c_uint32),
                    ("peak", ctypes.c_size_t), ("working", ctypes.c_size_t),
                    ("other", ctypes.c_size_t * 6), ("private", ctypes.c_size_t)]

    values = Counters()
    values.cb = ctypes.sizeof(values)
    handle = ctypes.c_void_p(int(process._handle))
    if not ctypes.windll.psapi.GetProcessMemoryInfo(handle, ctypes.byref(values), values.cb):
        raise ctypes.WinError()
    return dict(peak_working_mib=round(values.peak / 2**20, 1),
                private_commit_mib=round(values.private / 2**20, 1))


def request(port, key, body=None):
    client = http.client.HTTPConnection("127.0.0.1", port, timeout=30)
    headers = {"Authorization": "Bearer " + key, "Content-Type": "application/json"}
    try:
        if body is None:
            client.request("GET", "/health", headers=headers)
        else:
            client.request("POST", "/v1/chat/completions", json.dumps(body).encode(), headers)
        response = client.getresponse()
        if response.status != 200:
            raise RuntimeError(f"Local inference HTTP {response.status}")
        return json.loads(response.read())
    finally:
        client.close()


def benchmark(version, threads, inputs, compact=False):
    model = LAB / f"hymt{version}/Hy-MT{version}-1.8B-Q4_K_M.gguf"
    with model.open("rb") as handle:
        if hashlib.file_digest(handle, "sha256").hexdigest() != SHA256[version]:
            raise ValueError(f"Unexpected model digest for {model.name}")
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    key = secrets.token_hex(24)
    command = [str(SERVER), "-m", str(model), "--offline", "--no-webui", "--device", "none",
               "--no-cache-prompt", "--host", "127.0.0.1", "--port", str(port), "-np", "1",
               "-c", "512" if compact else "2048", "-t", str(threads), "-tb", str(threads), "--jinja"]
    if compact:
        command.extend(["--no-repack", "-b", "128", "-ub", "64", "--cache-ram", "0"])
    rows = []
    start = time.perf_counter()
    process = subprocess.Popen(command, cwd=model.parent, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                               env={**os.environ, "LLAMA_API_KEY": key}, creationflags=subprocess.CREATE_NO_WINDOW)
    try:
        while True:
            if process.poll() is not None:
                raise RuntimeError(f"Server exited with code {process.returncode}")
            if time.perf_counter() - start > 30:
                raise TimeoutError("Local server startup")
            try:
                if request(port, key).get("status") == "ok":
                    break
            except (OSError, RuntimeError):
                pass
            time.sleep(.05)
        ready_ms = round((time.perf_counter() - start) * 1000, 2)
        for name, text, context in inputs:
            message = {"role": "user", "content": prompt(text, context)}
            start = time.perf_counter()
            result = request(port, key, dict(SAMPLING, messages=[message]))
            elapsed = round((time.perf_counter() - start) * 1000, 2)
            choice = result["choices"][0]
            rows.append(dict(id=name, source=text, previous=context, output=choice["message"]["content"],
                             elapsed_ms=elapsed, stop=choice["finish_reason"],
                             tokens=result["usage"]["completion_tokens"]))
        times = sorted(r["elapsed_ms"] for r in rows)
        return dict(model=model.name, sha256=SHA256[version], threads=threads, ready_ms=ready_ms,
                    median_ms=round(statistics.median(times), 2), p95_ms=times[math.ceil(.95*len(times))-1],
                    **memory(process), rows=rows)
    finally:
        if process.poll() is None:
            process.terminate()
        process.wait(10)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--model", type=int, choices=(2, 3), required=True)
    parser.add_argument("--threads", type=int, choices=(2, 4), default=4)
    parser.add_argument("--smoke", action="store_true")
    parser.add_argument("--compact", action="store_true", help="Compare memory usage on short subtitles")
    args = parser.parse_args()
    samples = cases()
    run = benchmark(args.model, args.threads, samples[:1] if args.smoke else samples, args.compact)
    run["compact"] = args.compact
    run["sampling"] = SAMPLING
    name = f"mt{args.model}-t{args.threads}-" + time.strftime("%Y%m%d-%H%M%S") + ".json"
    dest = LAB / "hymt2" / name
    dest.parent.mkdir(parents=True, exist_ok=True)
    with dest.open("x", encoding="utf-8") as f:
        json.dump(run, f, ensure_ascii=False, indent=2)
    print(dest, {k: v for k, v in run.items() if k not in ("rows", "sampling")})
