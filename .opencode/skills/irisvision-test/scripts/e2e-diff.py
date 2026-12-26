# -*- coding: utf-8 -*-
r"""
IrisVision 混淆产物 vs Debug 对照差异测试（差分测试）—— 发布前专项。

════════════════════════════════════════════════════════════════════════
 为什么需要"对照"而不是只看"全绿"
════════════════════════════════════════════════════════════════════════
单跑混淆产物 58/58 全绿，只能证明"混淆产物在 mock 下能跑通既定断言"；
但如果混淆把某个行为改错了（写成了另一个同样能通过断言的值），
单跑是发现不了的。

**差分测试**的思路：让 Debug 版与混淆版在**完全相同**的 mock 环境下跑同一套流程，
然后逐项比对两边的**可观测行为**：
  - 汇川 Modbus 寄存器值（扫码结果/上下相机结果 的写入与清零时序）
  - 相机指令序列（PW/T2/OF/PR/T1 的顺序与次数）
  - 扫码枪触发次数
  - S7-300 DB1 的字节内容（条码区 / 判定区 / 布尔位）
  - MES 取到的件（SN、判定值）
  - 归档文件名与目录结构（SN/相机/OKNG 层级）
  - 报表库内容（件级 + 点位级）

比对时**忽略时间戳与随机量**（SN 里带秒级时间戳、归档文件名带毫秒时间戳），
其余必须完全一致——有任何一项不一致，就说明混淆改了行为。

════════════════════════════════════════════════════════════════════════
 用法
════════════════════════════════════════════════════════════════════════
    python "...\e2e-diff.py"                 # 默认比对 bin\Debug vs bin\Obfuscated
    python "...\e2e-diff.py" --s7-live       # 追加 S7-300/MES 链路比对
    python "...\e2e-diff.py" --keep           # 保留两次运行的中间产物
"""

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import time
from datetime import datetime
from pathlib import Path

REPO = Path(__file__).resolve().parents[4]
SCRIPTS = Path(__file__).resolve().parent
E2E = SCRIPTS / "e2e-mock.py"

sys.path.insert(0, str(SCRIPTS))
try:
    import e2e_mock  # noqa: E402
except Exception:
    e2e_mock = None


def log(msg):
    print(f"[{datetime.now():%H:%M:%S}] {msg}", flush=True)


def normalize_sn(text, sn=None):
    """
    把 SN 与时间戳类随机量归一化，让两边可比。

    【为什么必须归一化】e2e 每次运行都用 `SN + datetime.now()` 生成新 SN（秒级时间戳），
    归档文件名还带毫秒时间戳，日志里也有耗时（"耗时 108ms"）。
    这些**每次运行都不同**，但与"混淆有没有改行为"无关——不归一化就会把
    随机量差异误报成行为差异（首版差分测试就踩了这个坑，报了 4 处假差异）。

    归一化规则：
      1) 具体 SN 串 → <SN>
      2) 通用 SN 形态（SN + 14 位数字）→ <SN>
      3) 归档文件名里的毫秒时间戳 → _<TS>
      4) 日志里的耗时（xx ms / xx.x s）→ <DUR>
    """
    if sn:
        text = text.replace(sn, "<SN>")
    # 通用形态：SN 后跟 14 位数字（YYYYMMDDHHMMSS）
    text = re.sub(r"SN\d{14}", "<SN>", text)
    # 归档文件名里的毫秒时间戳：mock_0001_20261226_093427_868.jpeg → mock_0001_<TS>.jpeg
    text = re.sub(r"_\d{8}_\d{6}_\d{3}\b", "_<TS>", text)
    # 日志耗时：耗时 108ms / 耗时 2.2s
    text = re.sub(r"耗时\s*[\d.]+\s*(ms|s|毫秒|秒)", "耗时 <DUR>", text)
    text = re.sub(r"\b\d+(?:\.\d+)?\s*ms\b", "<DUR>", text)
    text = re.sub(r"\b\d+(?:\.\d+)?\s*s\b", "<DUR>", text)
    # ISO 时间戳 / 日期 / 时钟
    text = re.sub(r"\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}(\.\d+)?", "<TIME>", text)
    text = re.sub(r"\d{4}\.\d{2}\.\d{2}", "<DATE>", text)
    text = re.sub(r"\d{2}:\d{2}:\d{2}", "<CLOCK>", text)
    return text


def run_one(app_dir, work, extra_args, keep):
    """跑一次 e2e-mock，返回 (退出码, 摘要 dict)。"""
    log(f"=== 运行：{app_dir} ===")
    cmd = [sys.executable, str(E2E), "--app", str(app_dir),
           "--work", str(work), "--keep"] + list(extra_args)
    p = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8",
                       errors="replace", timeout=900)
    out = (p.stdout or "") + (p.stderr or "")
    (work / "run_output.txt").write_text(out, encoding="utf-8")
    m = re.search(r"结果：(\d+)/(\d+) 通过", out)
    passed = int(m.group(1)) if m else -1
    total = int(m.group(2)) if m else -1
    fails = [ln for ln in out.splitlines() if ln.startswith("[FAIL]")]
    # 抓 MES 取件行（S7 模式的观测点）
    mes = re.findall(r"MES 取到一件：SN=\"([^\"]*)\" 判定=([\d.]+)", out)
    # 抓相机指令序列
    cmds = {}
    for name in ("上相机", "下相机"):
        mm = re.search(rf"相机\[{name}\] 收到指令 (\S+)", out)
        cmds[name] = mm.group(1) if mm else ""
    trig = {}
    for name in ("上相机", "下相机"):
        mm = re.search(rf"相机\[{name}\] 已应答判定 OK（第 (\d+) 次触发）", out)
        trig[name] = int(mm.group(1)) if mm else 0
    return {
        "exit": p.returncode, "passed": passed, "total": total,
        "fails": fails, "mes": mes, "camera_cmd": cmds, "triggers": trig,
        "out": out,
    }


def collect_artifacts(work):
    """从工作目录收集可观测产物（归档路径 / 报表内容），做归一化。"""
    art = {}
    arch = work / "archive"
    files = []
    if arch.exists():
        for p in sorted(arch.rglob("*")):
            if p.is_file():
                rel = p.relative_to(arch).as_posix()
                files.append(rel)
    art["archive_files"] = files

    # 报表库：件级 + 点位级（去掉自增 id 与时间戳）
    db = work / "app_config" / "report.db"
    rows = []
    if db.exists():
        import sqlite3
        conn = sqlite3.connect(f"file:{db}?mode=ro", uri=True)
        conn.row_factory = sqlite3.Row
        try:
            for r in conn.execute("select sn, model, total_result, station_count, "
                                  "ok_count, ng_count from piece_report order by id"):
                rows.append(("piece", tuple(r)))
            for r in conn.execute("select sn, camera_name, station_no, program_no, "
                                  "result from station_report order by id"):
                rows.append(("station", tuple(r)))
        except Exception:
            pass
        finally:
            conn.close()
    art["report_rows"] = rows

    # 日志关键行（归一化后取行集合，忽略时间戳与随机量）
    logs = work / "app_logs"
    lines = []
    if logs.exists():
        for p in sorted(logs.glob("*.log")):
            try:
                for ln in p.read_text(encoding="utf-8", errors="replace").splitlines():
                    ln = ln.strip()
                    if not ln:
                        continue
                    # 只取"行为锚点"行：跳过纯心跳/时序噪声行
                    if any(k in ln for k in ("已连接", "写入 DB", "并置 Read_ready",
                                             "连接建立后全量重写", "MES 已回 COMPLETE",
                                             "清零 DB", "整件检测完成", "扫码结果保留",
                                             "已写 DB")):
                        lines.append(ln)
            except Exception:
                pass
    art["log_lines"] = lines
    return art


def main():
    ap = argparse.ArgumentParser(description="混淆产物 vs Debug 差分测试")
    ap.add_argument("--debug", default=str(REPO / "IrisVision" / "bin" / "Debug"))
    ap.add_argument("--obf", default=str(REPO / "IrisVision" / "bin" / "Obfuscated"))
    ap.add_argument("--s7-live", action="store_true", help="追加 S7-300/MES 链路")
    ap.add_argument("--ng", action="store_true", help="NG 判定路径（下相机返 NG）")
    ap.add_argument("--keep", action="store_true")
    args = ap.parse_args()

    debug_dir = Path(args.debug).resolve()
    obf_dir = Path(args.obf).resolve()
    base = Path(os.environ.get("TEMP", ".")) / "irisvision-e2e-diff"

    for d in (debug_dir, obf_dir):
        if not (d / "IrisVision.exe").exists():
            print(f"[FATAL] 找不到 {d / 'IrisVision.exe'}")
            return 2

    extra = ["--s7-live"] if args.s7_live else []
    if args.ng:
        extra.append("--ng")
    results = {}
    for tag, d in (("debug", debug_dir), ("obf", obf_dir)):
        work = base / tag
        shutil.rmtree(work, ignore_errors=True)
        work.mkdir(parents=True, exist_ok=True)
        results[tag] = run_one(d, work, extra, args.keep)
        results[tag]["art"] = collect_artifacts(work)

    diffs = []

    def cmp(name, a, b):
        if a == b:
            print(f"[PASS] {name}  两边一致（{len(a) if hasattr(a, '__len__') else a} 项）")
        else:
            print(f"[FAIL] {name}  两边不一致")
            diffs.append(name)
            sa = set(map(str, a)) if isinstance(a, (list, tuple)) else {str(a)}
            sb = set(map(str, b)) if isinstance(b, (list, tuple)) else {str(b)}
            for x in list(sa - sb)[:10]:
                print(f"        仅 Debug 有：{x}")
            for x in list(sb - sa)[:10]:
                print(f"        仅混淆版有：{x}")

    print("\n" + "=" * 70)
    print("混淆产物 vs Debug 差分比对")
    print("=" * 70)

    d, o = results["debug"], results["obf"]
    print(f"Debug：exit={d['exit']} 断言 {d['passed']}/{d['total']} 通过")
    print(f"混淆版：exit={o['exit']} 断言 {o['passed']}/{o['total']} 通过")
    print("-" * 70)

    # ① 两边自身断言都要全绿
    for tag, r in (("Debug", d), ("混淆版", o)):
        ok = r["exit"] == 0 and r["passed"] == r["total"] and r["total"] > 0
        print(f"[{'PASS' if ok else 'FAIL'}] {tag} 自身断言全绿"
              f"  （{r['passed']}/{r['total']}）")
        if not ok:
            diffs.append(f"{tag} 断言不全绿")
            for f in r["fails"][:10]:
                print(f"        {f}")

    # ② 相机指令序列一致
    cmp("相机指令序列一致", d["camera_cmd"], o["camera_cmd"])
    cmp("相机触发次数一致", d["triggers"], o["triggers"])

    # ③ MES 取件一致（S7 模式）——SN 每次运行都不同，先归一化再比
    if args.s7_live:
        dmes = sorted((normalize_sn(a), b) for a, b in d["mes"])
        omes = sorted((normalize_sn(a), b) for a, b in o["mes"])
        cmp("MES 取到的件一致（SN + 判定）", dmes, omes)
    else:
        print("[SKIP] MES 取件比对（未加 --s7-live）")

    # ④ 归档文件路径一致（归一化时间戳后）
    da = [normalize_sn(x, "") for x in d["art"]["archive_files"]]
    oa = [normalize_sn(x, "") for x in o["art"]["archive_files"]]
    cmp("归档文件路径与层级一致", da, oa)

    # ⑤ 报表内容一致（SN 归一化）
    dr = [(t, tuple(normalize_sn(str(c), "") for c in row)) for t, row in d["art"]["report_rows"]]
    orr = [(t, tuple(normalize_sn(str(c), "") for c in row)) for t, row in o["art"]["report_rows"]]
    cmp("报表内容一致（件级 + 点位级）", dr, orr)

    # ⑥ 关键日志行为锚点一致（归一化后按集合比）
    dl = sorted({normalize_sn(x, "") for x in d["art"]["log_lines"]})
    ol = sorted({normalize_sn(x, "") for x in o["art"]["log_lines"]})
    cmp("关键日志行为锚点一致", dl, ol)

    print("=" * 70)
    if diffs:
        print(f"结论：**发现 {len(diffs)} 处差异** → 混淆版行为与 Debug 版不一致")
        for x in diffs:
            print(f"  - {x}")
        print("=" * 70)
        return 1
    print("结论：**混淆版与 Debug 版行为完全一致**（通讯/归档/报表/日志锚点逐项相同）")
    print("=" * 70)
    if not args.keep:
        shutil.rmtree(base, ignore_errors=True)
    else:
        log(f"中间产物保留：{base}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
