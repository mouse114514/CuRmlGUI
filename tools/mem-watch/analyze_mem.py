#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
analyze_mem.py — CuMemProbe 采集数据的运行时健康分析器（发布门禁）。

只读纯标准库。判定逻辑：
  * 每条曲线做最小二乘拟合，得「每分钟增速」+ R^2（趋势是否可信）；
  * 增长必须配一次「回吐」才算健康（锯齿 = 正常分配/回收），
    单调上涨且 R^2 高 = 泄漏；
  * 整数计数（纹理 / 材质 / 渲染纹理 / 玻璃层实例）不允许净增长；
  * P95 帧时间前后半段对比，看帧时间是否漂移；
  * 尖峰用 MAD 检测，只报告不判死刑（可能是场景切换，需要人看）。

退出码：0 = 健康，1 = 有观察项，2 = 判定泄漏。
"""

from __future__ import annotations

import glob
import math
import os
import sys
from dataclasses import dataclass, field

# ── 列名契约：与 samples/CuMemProbe/MemProbeCsv.cs 的 Header 必须一致 ──
# 曾是 20 列：glass_visible 已删（GpuGlassLayer 是纯 C# 类，无法枚举实例，
# 那列结构上就测不到，留着只会产生永远的缺失项）。
HEADER = (
    "t,elapsed_s,frame,ws_mb,gc_false_mb,gc_true_mb,gc0,gc1,gc2,"
    "rt_count,tex_count,mat_count,shd_count,glass_layers,"
    "p95_fd_ms,max_fd_ms,frames,screen_w,screen_h"
).split(",")

PLACEHOLDERS = {"", "-", "nan", "inf", "-inf"}

# ── 阈值（可按机型调整）──────────────────────────────────────────
LEAK_MB_PER_MIN = 0.50        # 内存曲线：每分钟净增长超过此值 + 趋势可信 → 泄漏
HEAP_LEAK_MB_PER_MIN = 0.30   # 托管堆：更快泄漏，阈值更严
GC2_HIGH_PER_MIN = 3.0        # gen2 回收次数/分钟
GC2_SEVERE_PER_MIN = 8.0
RECOVERY_RATIO = 0.50         # 回落幅度需 >= 总升幅的 50% 才算「正常锯齿」
SPIKE_MAD_K = 3.0             # |Δ| > k*MAD 视为尖峰
FD_DEGRADE_RATIO = 1.50       # 后半段 P95 / 前半段 P95 超过此值 = 帧时间漂移


@dataclass
class Verdict:
    name: str
    state: str                      # HEALTHY / WATCH / LEAK
    detail: str
    slope_per_min: float | None = None
    r2: float | None = None


@dataclass
class Report:
    path: str
    rows: int
    seconds: float
    series: dict = field(default_factory=dict)
    verdicts: list = field(default_factory=list)
    spikes: list = field(default_factory=list)
    meta: list = field(default_factory=list)


def _num(s: str):
    s = (s or "").strip()
    if s in PLACEHOLDERS:
        return None
    try:
        return float(s)
    except ValueError:
        return None


def load(path: str) -> Report:
    rep = Report(path=path, rows=0, seconds=0.0)
    with open(path, "r", encoding="utf-8-sig", newline="") as fh:
        header = fh.readline().rstrip("\r\n")
        if not header:
            raise ValueError("空文件")
        cols = [c.strip() for c in header.split(",")]
        missing = [c for c in HEADER if c not in cols]
        if missing:
            print("!! 列名契约漂移：采集器表头缺列 %s" % ", ".join(missing))
            print("   请同步 MemProbePlugin.Header 与 analyze_mem.py 的 HEADER")
            sys.exit(3)
        idx = {c: i for i, c in enumerate(cols)}

        rows = []
        for line in fh:
            parts = line.rstrip("\r\n").split(",")
            if len(parts) < len(cols):
                parts += [""] * (len(cols) - len(parts))
            rows.append(parts)
        rep.rows = len(rows)
        if not rows:
            raise ValueError("没有数据行")

        for col in HEADER:
            s = []
            for p in rows:
                v = _num(p[idx[col]])
                if v is not None:
                    s.append((float(p[idx["t"]]), v))
            if s:
                rep.series[col] = s

        t0 = float(rows[0][idx["t"]])
        t1 = float(rows[-1][idx["t"]])
        rep.seconds = max(0.0, t1 - t0)
        return rep


def linfit(s: list[tuple[float, float]]):
    """返回 (斜率 per 秒, R^2)。少于 3 点不足以判定。"""
    n = len(s)
    if n < 3:
        return None, None
    xs = [p[0] for p in s]
    ys = [p[1] for p in s]
    mx = sum(xs) / n
    my = sum(ys) / n
    sxx = sum((x - mx) ** 2 for x in xs)
    if sxx <= 0:
        return None, None
    sxy = sum((x - mx) * (y - my) for x, y in zip(xs, ys))
    slope = sxy / sxx
    intercept = my - slope * mx
    ss_tot = sum((y - my) ** 2 for y in ys)
    ss_res = sum((y - (slope * x + intercept)) ** 2 for x, y in zip(xs, ys))
    r2 = 1.0 - ss_res / ss_tot if ss_tot > 0 else 1.0
    return slope, r2


def _drop_ratio(s: list[tuple[float, float]]):
    """最大单次回落 / 总升幅。用于区分「泄漏」与「正常锯齿」。"""
    ys = [v for _, v in s]
    rise = max(ys) - min(ys)
    if rise <= 0:
        return 1.0
    drop = 0.0
    for a, b in zip(ys, ys[1:]):
        d = a - b
        if d > drop:
            drop = d
    return drop / rise


def classify_memory(rep: Report, col: str, leak_threshold: float) -> Verdict:
    s = rep.series.get(col)
    name = "%s (%s)" % (col, "MB")
    if s is None or len(s) < 3:
        return Verdict(name, "WATCH", "数据点不足（%d）" % (0 if s is None else len(s)))

    slope, r2 = linfit(s)
    per_min = (slope or 0.0) * 60.0
    drop = _drop_ratio(s)
    first, last = s[0][1], s[-1][1]
    span = "起 %.1f → 末 %.1f MB" % (first, last)

    if per_min >= leak_threshold and (r2 or 0) >= 0.60 and drop < RECOVERY_RATIO:
        return Verdict(name, "LEAK",
                       "增速 %.2f MB/min（阈值 %.2f），R²=%.2f，"
                       "最大回落仅占总升幅 %.0f%% → 无回收迹象。%s"
                       % (per_min, leak_threshold, r2, drop * 100, span))
    if per_min >= leak_threshold * 0.5:
        return Verdict(name, "WATCH",
                        "增速 %.2f MB/min，R²=%.2f，回落 %.0f%%；趋势不足以定论"
                        "（观察窗口 %.0fs 偏短，建议 ≥5 分钟）。%s"
                        % (per_min, r2 or 0, drop * 100, rep.seconds, span))
    return Verdict(name, "HEALTHY",
                    "增速 %.2f MB/min，R²=%.2f，回落 %.0f%% → %s"
                    % (per_min, r2 or 0, drop * 100, span),
                    slope_per_min=per_min, r2=r2)


def classify_counter(rep: Report, col: str) -> Verdict:
    """整数资源计数：不允许净增长，且要有「增一次就减一次」的持平证据。"""
    s = rep.series.get(col)
    if s is None or len(s) < 2:
        return Verdict(col, "WATCH", "数据点不足")
    ys = [int(round(v)) for _, v in s]
    net = ys[-1] - ys[0]
    inc = sum(1 for a, b in zip(ys, ys[1:]) if b > a)
    dec = sum(1 for a, b in zip(ys, ys[1:]) if b < a)

    if net > 0 and dec == 0:
        return Verdict(col, "LEAK",
                       "净增 +%d（首 %d → 末 %d），全程无一次回落 → 只增不减" % (net, ys[0], ys[-1]))
    if net > 0:
        return Verdict(col, "WATCH",
                       "净增 +%d（首 %d → 末 %d），但有 %d 次回落；需更长窗口确认"
                       % (net, ys[0], ys[-1], dec))
    return Verdict(col, "HEALTHY",
                    "净 %d（首 %d → 末 %d），增 %d 次 / 减 %d 次"
                    % (net, ys[0], ys[-1], inc, dec))


def classify_gc2(rep: Report) -> Verdict:
    s = rep.series.get("gc2")
    if not s or len(s) < 2 or rep.seconds <= 0:
        return Verdict("gc2 (gen2/min)", "WATCH", "数据点不足")
    total = s[-1][1] - s[0][1]
    per_min = total / rep.seconds * 60.0
    if per_min >= GC2_SEVERE_PER_MIN:
        return Verdict("gc2 (gen2/min)", "LEAK",
                        "%.1f 次/分钟 ≥ %.1f → 大对象/长寿命分配压力严重" % (per_min, GC2_SEVERE_PER_MIN))
    if per_min >= GC2_HIGH_PER_MIN:
        return Verdict("gc2 (gen2/min)", "WATCH",
                        "%.1f 次/分钟 ≥ %.1f → GC 压力大，配合堆曲线看是否伴随增长" % (per_min, GC2_HIGH_PER_MIN))
    return Verdict("gc2 (gen2/min)", "HEALTHY", "%.1f 次/分钟" % per_min)


def classify_frame(rep: Report) -> Verdict:
    s = rep.series.get("p95_fd_ms")
    if not s or len(s) < 4:
        return Verdict("p95_fd_ms", "WATCH", "数据点不足")
    ys = [v for _, v in s]
    half = len(ys) // 2
    a = sum(ys[:half]) / half
    b = sum(ys[half:]) / (len(ys) - half)
    peak = max(ys)
    if b > a * FD_DEGRADE_RATIO and a > 0:
        return Verdict("p95_fd_ms", "WATCH",
                        "后半段均值 %.2fms 是前半段 %.2fms 的 %.2f 倍（峰值 %.2fms）→ 帧时间漂移"
                        % (b, a, b / a, peak))
    return Verdict("p95_fd_ms", "HEALTHY",
                    "前半 %.2fms → 后半 %.2fms，峰值 %.2fms" % (a, b, peak))


def find_spikes(rep: Report, col: str):
    s = rep.series.get(col)
    if not s or len(s) < 4:
        return
    ys = [v for _, v in s]
    ds = [abs(b - a) for a, b in zip(ys, ys[1:])]
    med = median(ds)
    mad = median([abs(d - med) for d in ds])
    floor = max(SPIKE_MAD_K * mad, 2.0)
    for i, d in enumerate(ds):
        if d >= floor:
            rep.spikes.append((col, s[i + 1][0], d, ys[i], ys[i + 1]))


def median(xs):
    if not xs:
        return 0.0
    ys = sorted(xs)
    n = len(ys)
    return ys[n // 2] if n % 2 else (ys[n // 2 - 1] + ys[n // 2]) / 2.0


BLOCKS = " ▁▂▃▄▅▆▇█"


def spark(s, width=48):
    """把一条曲线压成 48 列的方块图，肉眼看趋势。"""
    ys = [v for _, v in s]
    if not ys:
        return ""
    if len(ys) > width:
        buckets = [[] for _ in range(width)]
        for k, v in enumerate(ys):
            buckets[min(width - 1, k * width // len(ys))].append(v)
        ys = [sum(b) / len(b) for b in buckets if b]
    lo, hi = min(ys), max(ys)
    if hi - lo <= 0:
        return BLOCKS[1] * len(ys)
    return "".join(BLOCKS[min(len(BLOCKS) - 1, int((v - lo) / (hi - lo) * (len(BLOCKS) - 1)))]
                   for v in ys)


def analyze(path: str) -> Report:
    rep = load(path)
    find_spikes(rep, "ws_mb")
    find_spikes(rep, "gc_false_mb")

    rep.verdicts.append(classify_memory(rep, "ws_mb", LEAK_MB_PER_MIN))
    rep.verdicts.append(classify_memory(rep, "gc_false_mb", HEAP_LEAK_MB_PER_MIN))
    rep.verdicts.append(classify_memory(rep, "gc_true_mb", HEAP_LEAK_MB_PER_MIN))
    rep.verdicts.append(classify_gc2(rep))
    for c in ("rt_count", "tex_count", "mat_count", "shd_count", "glass_layers"):
        rep.verdicts.append(classify_counter(rep, c))
    rep.verdicts.append(classify_frame(rep))

    heap_slope = rep.verdicts[1].slope_per_min or 0.0
    gc2 = rep.verdicts[3]
    if (heap_slope > 0 and gc2.state in ("WATCH", "LEAK")):
        rep.meta.append("堆曲线随 GC 次数一起上抬 → 分配速率本身偏高（字符串/数组 churn），"
                        "不完全是对象泄漏。")
    return rep


def build(rep: Report) -> tuple[str, int]:
    """生成报告文本 + 退出码。文本单独返回，便于同时落盘。"""
    w = 64
    o: list[str] = []
    a = o.append

    a("=" * w)
    a("CuMemProbe 运行时健康分析")
    a("  文件      : %s" % os.path.basename(rep.path))
    a("  数据行    : %d    观察窗口 %.1fs（%.1f 分钟）" % (rep.rows, rep.seconds, rep.seconds / 60))
    a("=" * w)

    a("\n-- 关键曲线 --")
    for c in ("ws_mb", "gc_false_mb", "p95_fd_ms", "rt_count"):
        s = rep.series.get(c)
        if not s:
            continue
        ys = [v for _, v in s]
        a("  %-11s %s\n                 min %.2f / max %.2f / 末 %.2f"
          % (c, spark(s), min(ys), max(ys), ys[-1]))

    a("\n-- 判定 --")
    counts = {"LEAK": 0, "WATCH": 0, "HEALTHY": 0}
    for v in rep.verdicts:
        counts[v.state] += 1
        mark = {"LEAK": "✗", "WATCH": "⚠", "HEALTHY": "✓"}[v.state]
        a("  %s [%-7s] %-26s %s" % (mark, v.state, v.name, v.detail))

    if rep.spikes:
        a("\n-- 尖峰（需人工判断，可能是场景切换）--")
        for col, t, d, va, vb in rep.spikes[:10]:
            a("  %s @ t=%.1fs  Δ%.2f  (%.2f → %.2f)" % (col, t, d, va, vb))

    for m in rep.meta:
        a("\n  · %s" % m)

    a("\n" + "=" * w)
    if counts["LEAK"]:
        a("结论：发现 %d 项泄漏 → 不可发布（退出码 2）" % counts["LEAK"])
        return "\n".join(o), 2
    if counts["WATCH"]:
        a("结论：%d 项观察项，0 泄漏（退出码 1）。建议延长观察窗口后复采。" % counts["WATCH"])
        return "\n".join(o), 1
    a("结论：全部 %d 项健康（退出码 0）。" % counts["HEALTHY"])
    return "\n".join(o), 0


def save_report(csv_path: str, text: str) -> None:
    """把报告同时写成 UTF-8 文件。

    控制台这一路不可控：中文 Windows 的 cmd 是 GBK，报告里的方块/✓/→ 一旦被
    管道或重定向捕获，就会按控制台代码页解码成乱码。落一份 UTF-8 文件，
    报告就永远可读 —— 门禁判定靠退出码，报告靠这个文件，两者都不受控制台影响。
    失败绝不影响退出码。
    """
    try:
        d = os.path.dirname(os.path.abspath(csv_path))
        with open(os.path.join(d, "memwatch-report.txt"), "w", encoding="utf-8", newline="") as fh:
            fh.write(text + "\n")
    except Exception:
        pass


def render(rep: Report) -> int:
    text, code = build(rep)
    save_report(rep.path, text)
    print(text)
    return code


def latest(pattern: str) -> str | None:
    hits = sorted(glob.glob(pattern))
    return hits[-1] if hits else None


def _harden_stdio() -> None:
    """把标准输出/错误重配成 UTF-8。

    中文 Windows 的控制台编码是 GBK，而报告里要打印 ▁▂▃ / ✓ / ⚠ / → 这些
    GBK 没有的字符 —— 不处理就会 UnicodeEncodeError，门禁脚本直接崩掉（退出码 1），
    看起来像「有观察项」，实际是根本没跑完。宁可显示成乱码也不要崩。
    """
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except Exception:
            pass


def main(argv):
    _harden_stdio()
    args = [a for a in argv if not a.startswith("-")]
    if not args:
        d = os.environ.get("MEMWATCH_DIR")
        if not d:
            print("用法: analyze_mem.py <memwatch-*.csv> [...]")
            print("      或设置 MEMWATCH_DIR 后不带参数，自动取最新一份")
            return 3
        pick = latest(os.path.join(d, "memwatch-*.csv"))
        if not pick:
            print("!! %s 下没有 memwatch-*.csv" % d)
            return 3
        args = [pick]

    worst = 0
    for path in args:
        try:
            rep = analyze(path)
        except Exception as e:
            print("!! 无法分析 %s：%s" % (path, e))
            return 3
        code = render(rep)
        worst = max(worst, code)
        print()
    return worst


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))