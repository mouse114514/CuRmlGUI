#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
make_fixture.py — 为 analyze_mem.py 造合成采集数据。

为什么需要：真实采集必须在游戏里跑（Steam 得开着），没法在这里自动化。
分析器是发布门禁，它本身必须被验证 —— 所以用与采集器同表头（直接 import HEADER，
避免两处漂移）的合成曲线，把「健康 / 观察项 / 泄漏 / 表头漂移」四种退出码钉死。

用法: make_fixture.py [outdir]
退出码: 0 = 四种情形全部按预期判定，1 = 有不符合
"""

from __future__ import annotations

import math
import os
import random
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from analyze_mem import HEADER  # noqa: E402

INTERVAL = 1.0
SLOW_EVERY = 15


def _row(i: int, f) -> list[str]:
    """f(col, i) -> 值或 '-'；按 HEADER 顺序拼。"""
    return [f(c, i) for c in HEADER]


def write(outdir: str, name: str, values) -> str:
    path = os.path.join(outdir, name)
    with open(path, "w", encoding="utf-8", newline="") as fh:
        fh.write(",".join(HEADER) + "\n")
        for i, row in enumerate(values):
            fh.write(",".join(str(v) for v in row) + "\n")
    return path


def healthy(n: int = 301, seed: int = 7) -> list[str]:
    """锯齿上升 + 回吐，计数全平，gen2 温和。"""
    rnd = random.Random(seed)

    def gen(col, i):
        t = i * INTERVAL
        slow = i % SLOW_EVERY == 0
        if col == "t":
            return round(t, 3)
        if col == "elapsed_s":
            return round(t, 3)
        if col == "frame":
            return 30000 + i * 16
        if col == "ws_mb":
            saw = 4200.0 + 6.0 * math.sin(i * 0.25) + rnd.uniform(-0.6, 0.6)
            return round(saw, 2)
        if col == "gc_false_mb":
            return round(70.0 + 12.0 * math.sin(i * 0.4) + rnd.uniform(-1.0, 1.0), 2)
        if col == "gc_true_mb":
            return "-" if not slow else round(72.0 + rnd.uniform(-1.5, 1.5), 2)
        if col == "gc0":
            return 9000 + i * 2
        if col == "gc1":
            return 700 + i // 8
        if col == "gc2":
            return 120 + i // 25
        if col == "rt_count":
            return "-" if not slow else 42
        if col == "tex_count":
            return "-" if not slow else 1812
        if col == "mat_count":
            return "-" if not slow else 907
        if col == "shd_count":
            return "-" if not slow else 241
        if col == "glass_layers":
            return "-" if not slow else 1
        if col == "glass_visible":
            return "-" if not slow else 1
        if col == "p95_fd_ms":
            return round(3.20 + rnd.uniform(-0.15, 0.20), 3)
        if col == "max_fd_ms":
            return round(6.1 + rnd.uniform(-0.4, 1.2), 3)
        if col == "frames":
            return 30000 + i * 16
        if col == "screen_w":
            return 1280
        if col == "screen_h":
            return 720
        raise KeyError(col)

    return [_row(i, gen) for i in range(n)]


def watch(n: int = 121, seed: int = 11) -> list[str]:
    """温和正斜率但窗口短（2 分钟）→ 趋势不足以定论。"""
    rnd = random.Random(seed)

    def gen(col, i):
        t = i * INTERVAL
        slow = i % SLOW_EVERY == 0
        if col in ("t", "elapsed_s"):
            return round(t, 3)
        if col == "frame":
            return 30000 + i * 16
        if col == "ws_mb":
            return round(4200.0 + i * 0.006 + rnd.uniform(-0.5, 0.5), 2)   # 0.36 MB/min
        if col == "gc_false_mb":
            return round(70.0 + i * 0.003 + rnd.uniform(-0.8, 0.8), 2)
        if col == "gc_true_mb":
            return "-" if not slow else round(72.0 + rnd.uniform(-1.0, 1.0), 2)
        if col == "gc0":
            return 9000 + i * 2
        if col == "gc1":
            return 700 + i // 8
        if col == "gc2":
            return 120 + i // 25
        if col == "rt_count":
            return "-" if not slow else 42
        if col == "tex_count":
            return "-" if not slow else 1812
        if col == "mat_count":
            return "-" if not slow else 907
        if col == "shd_count":
            return "-" if not slow else 241
        if col == "glass_layers":
            return "-" if not slow else 1
        if col == "glass_visible":
            return "-" if not slow else 1
        if col == "p95_fd_ms":
            return round(3.20 + rnd.uniform(-0.15, 0.20), 3)
        if col == "max_fd_ms":
            return round(6.1 + rnd.uniform(-0.4, 1.2), 3)
        if col == "frames":
            return 30000 + i * 16
        if col == "screen_w":
            return 1280
        if col == "screen_h":
            return 720
        raise KeyError(col)

    return [_row(i, gen) for i in range(n)]


def leak(n: int = 301, seed: int = 23) -> list[str]:
    """线性上涨 + 只增不减的计数 + gen2 高压 + 帧时间漂移。"""
    rnd = random.Random(seed)

    def gen(col, i):
        t = i * INTERVAL
        slow = i % SLOW_EVERY == 0
        if col in ("t", "elapsed_s"):
            return round(t, 3)
        if col == "frame":
            return 30000 + i * 16
        if col == "ws_mb":
            return round(4200.0 + i * 0.015 + rnd.uniform(-0.3, 0.3), 2)   # 0.9 MB/min
        if col == "gc_false_mb":
            return round(70.0 + i * 0.008 + rnd.uniform(-0.5, 0.5), 2)       # 0.48 MB/min
        if col == "gc_true_mb":
            return "-" if not slow else round(72.0 + (i // SLOW_EVERY) * 0.5, 2)
        if col == "gc0":
            return 9000 + i * 2
        if col == "gc1":
            return 700 + i // 8
        if col == "gc2":
            return 120 + i // 6      # 10 次/分钟 → 严重
        if col == "rt_count":
            return "-" if not slow else 42 + i // (SLOW_EVERY * 10)   # 只增不减
        if col == "tex_count":
            return "-" if not slow else 1812
        if col == "mat_count":
            return "-" if not slow else 907
        if col == "shd_count":
            return "-" if not slow else 241
        if col == "glass_layers":
            return "-" if not slow else 1
        if col == "glass_visible":
            return "-" if not slow else 1
        if col == "p95_fd_ms":
            return round(3.20 + i * 0.010 + rnd.uniform(-0.1, 0.1), 3)   # 3.2 → 6.2
        if col == "max_fd_ms":
            return round(6.1 + i * 0.02, 3)
        if col == "frames":
            return 30000 + i * 16
        if col == "screen_w":
            return 1280
        if col == "screen_h":
            return 720
        raise KeyError(col)

    return [_row(i, gen) for i in range(n)]


def drift(outdir: str) -> str:
    """表头少一列 → 契约漂移，分析器必须拒绝而不是错读。"""
    path = os.path.join(outdir, "drift.csv")
    cols = [c for c in HEADER if c != "gc_true_mb"]
    with open(path, "w", encoding="utf-8", newline="") as fh:
        fh.write(",".join(cols) + "\n")
        fh.write("1,1,2,3\n")
    return path


def run_analyzer(path: str) -> int:
    """跑一次分析器，只要退出码。

    子进程的 stdout 是 UTF-8（analyze_mem 会重配编码，因为报告里有 GBK 没有的
    方块字符），所以这里必须**按字节**收再显式解码 —— 用 text=True 会拿 locale
    的 GBK 去解，直接抛 UnicodeDecodeError 刷一屏 traceback。
    """
    p = subprocess.run(
        [sys.executable, os.path.join(HERE, "analyze_mem.py"), path],
        capture_output=True)
    if p.stdout:
        text = p.stdout.decode("utf-8", "replace")
        # 只回显判定结论，不把四份完整报告灌进自检输出
        for line in text.splitlines():
            if "结论" in line or "判定" in line:
                print("        " + line.strip())
    return p.returncode


def main() -> int:
    from analyze_mem import _harden_stdio
    _harden_stdio()
    outdir = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, "fixtures")
    os.makedirs(outdir, exist_ok=True)

    cases = [
        ("healthy.csv", healthy(), 0),
        ("watch.csv", watch(), 1),
        ("leak.csv", leak(), 2),
    ]
    bad = 0
    for name, values, want in cases:
        path = write(outdir, name, values)
        got = run_analyzer(path)
        ok = got == want
        bad += 0 if ok else 1
        print("[%-4s] %-12s 期望退出码 %d 实际 %d" % ("OK" if ok else "FAIL", name, want, got))

    d = drift(outdir)
    got = run_analyzer(d)
    ok = got == 3
    bad += 0 if ok else 1
    print("[%-4s] %-12s 期望退出码 3（契约漂移被拒绝）实际 %d" % ("OK" if ok else "FAIL", "drift.csv", got))

    if bad:
        print("!! %d 个情形不符合预期" % bad)
        return 1
    print("全部符合预期：健康→0，观察→1，泄漏→2，表头漂移→3")
    return 0


if __name__ == "__main__":
    sys.exit(main())