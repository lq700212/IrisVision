# -*- coding: utf-8 -*-
r"""
IrisVision 端到端通讯验证（Mock 全链路）—— 发布前专项，**不并入 run-all**。

════════════════════════════════════════════════════════════════════════
 这个脚本解决什么问题
════════════════════════════════════════════════════════════════════════
run-all.ps1 的三层（用例集 / UI 探针 / 进程冒烟）都不碰真实通讯协议：
它们能证明"代码逻辑没坏"，但证明不了"混淆产物还能跟 PLC、扫码枪、相机对话"。
V2.18.10 的事故（Obfuscar 的 HideStrings 写坏 8 个方法 → S7 心跳全丢、
现场表现为"连上即崩"）就是典型：Debug 版全绿，混淆版通讯全废。

本脚本用**真实协议**在本地把上位机围起来当"现场"：
  - 手写 Modbus TCP 主站（FC3/FC6，NModbus 从站的字节级对端）
  - Mock 扫码枪 TCP 服务端（连上收 LON → 每次触发推条码）
  - 两台 Mock 基恩士相机（PW/T2/OF/PR/T1 指令应答 + 真实 JPEG/iv4p 落 FTP）
  - 真实 SQLite 报表库 + 真实存图归档目录断言
于是"混淆有没有把通讯搞坏"变成一条命令、可重复、无需现场设备。

════════════════════════════════════════════════════════════════════════
 用法（发布前必跑；日常改代码跑 run-all.ps1 即可）
════════════════════════════════════════════════════════════════════════
    # 验证混淆产物（默认）
    powershell -ExecutionPolicy Bypass -File ".opencode\skills\irisvision-test\scripts\run-e2e-obf.ps1"

    # 验证 Debug 版（开发期对照，确认是我们的 mock 没问题还是产物有问题）
    python ".opencode\skills\irisvision-test\scripts\e2e-mock.py" --app "IrisVision\bin\Debug"

    # S7 中转故障专项（指向不可达 IP，验证退避重连不拖累生产）
    python "...\e2e-mock.py" --s7

    # 保留测试工作目录（排查失败用）
    python "...\e2e-mock.py" --keep

════════════════════════════════════════════════════════════════════════
 安全设计（为什么可以放心在开发机跑）
════════════════════════════════════════════════════════════════════════
1. **不碰源码、不碰 bin\Debug 配置**：只写目标产物目录下的 Config/Logs/MainSetting。
2. **产物目录原有运行时数据会被备份并恢复**：测试前把 `Config`/`Logs`/`MainSetting`
   整体移到工作目录，测试后移回——现场机器上跑也不会丢授权状态与报表库。
   （`--no-restore` 可关闭，仅当你确认产物目录是干净的测试副本时使用。）
3. **配置模板只读**：从 `IrisVision\bin\Debug\Config\appconfig.json` 读（或 --template 指定），
   改造后写入产物目录的**副本**，模板文件本身绝不改动。
4. 所有 mock 端口都可配（默认 502/19004/18500/18501），不会占用现场服务的端口。

════════════════════════════════════════════════════════════════════════
 断言覆盖（默认 43 条、--s7 46 条；任一条失败即非零退出）
════════════════════════════════════════════════════════════════════════
  通道① 扫码：PLC 40001=1 → 扫码枪收 LON → 推码 → 40004=1 → PLC 复位 → **40004 仍保留 1**
              （V3.0.9：通道释放保留）→ 上/下相机各拍 1 拍（e2e 把应检缩成 2 点位 = 整件检测完成）
              → **40004 清零 0**（V3.0.16）→ 第二件开始前为干净 0，第二件扫码重新写 1
  通道② 上相机：40002=1 → PW + T2 → 40005=1(OK) → PLC 复位 → 40005=0
  通道③ 下相机：40003=1 → PW + T2 → 40006=1(OK) → PLC 复位 → 40006=0
  归档：jpeg + iv4p 各 2 个、路径含 SN、FTP 源文件已删
  报表：件级 1 条（SN/型号/总结果/OK/NG/点位数）+ 点位明细 2 条（图片路径真实存在）
  日志：建站/上电初始化/SN/T2/归档/扫码结果保留 关键字 + 无未处理异常
        + 整件检测完成 → 扫码结果 40004 已清零 0 / 审计原因=整件检测完成清零（V3.0.16）
  生命周期：进程优雅退出（WM_CLOSE，ExitCode=0）
  --s7 追加：S7 中转已启动 / 连接失败并退避重试 ≥1 次 / 故障期间进程存活且生产照常

════════════════════════════════════════════════════════════════════════
 已知边界
════════════════════════════════════════════════════════════════════════
- 只覆盖 OK 判定路径；NG 路径（RT,...,NG 应答 → 40005=2 → 归档到 NG 目录）留待扩展
  （mock 相机应答里改 `"RT,00001,OK,01,OK"` 即可，断言期望值同步改）。
- 报表查询用只读连接（`mode=ro`），WAL 模式下进程运行中也能读到已提交数据。
- 关闭流程必须优雅（WM_CLOSE）：ReportService 的 SQLite 写线程 Dispose 时 Join 5s 落库，
  强杀会丢件级记录、让断言假失败。
"""

import argparse
import base64
import ctypes
import json
import os
import shutil
import socket
import sqlite3
import struct
import subprocess
import sys
import threading
import time
import traceback
from datetime import datetime
from pathlib import Path

# Windows 控制台默认 GBK，中文/长行会乱码或抛 UnicodeEncodeError → 强制 UTF-8
try:
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")
except Exception:
    pass

# ─────────────────────────── 路径与常量 ───────────────────────────
# 本文件位于 <repo>/.opencode/skills/irisvision-test/scripts/e2e-mock.py
# parents: [0]=scripts [1]=irisvision-test [2]=skills [3]=.opencode [4]=repo 根
REPO = Path(__file__).resolve().parents[4]

DEFAULT_APP = REPO / "IrisVision" / "bin" / "Obfuscated"
DEFAULT_TEMPLATE = REPO / "IrisVision" / "bin" / "Debug" / "Config" / "appconfig.json"
EXE_NAME = "IrisVision.exe"

# mock 端口（可被命令行覆盖；都是本地回环，不冲突现场服务）
MODBUS_PORT = 502          # 上位机 Modbus 从站（目标，不是我们监听）
SCANNER_PORT = 19004       # mock 扫码枪监听
CAM_UP_PORT = 18500        # mock 上相机监听
CAM_DN_PORT = 18501        # mock 下相机监听
S7_PORT = 102             # mock S7-300 监听（S7 标准 ISO-TCP 端口，与现场一致）

# S7-300 DB1 字节偏移与位号（现场点表，见 S7RelayConfig / docs/S7-300_MES中转指南）
S7_OFF_BOOL = 4200        # 4 个布尔共享字节（DBB4200）
S7_OFF_BARCODE = 4204     # Barcode = S7 String[18]（2 字节头 + 18 字节 = 20 字节）
S7_OFF_RESULT = 4224      # Result = REAL（4 字节大端 IEEE754）
S7_BARCODE_CHARS = 18
S7_DB_SIZE = 8432         # DB1 容量（现场固定 Array[0..8431] of Byte）
S7_BIT_PLC_HB = 0         # D4200.0 上位机写（PLC_heartbeat）
S7_BIT_MES_HB = 1         # D4200.1 MES 写（上位机只读）
S7_BIT_READY = 2          # D4200.2 上位机写（Read_ready）
S7_BIT_COMPLETE = 3       # D4200.3 MES 写（Read_compl / COMPLETE）

# PLC DataStore 索引（= 协议号 - 40001，见 docs/IrisVision.md §5.5）
IDX_SCAN_REQ, IDX_SCAN_RES = 1, 4
IDX_UP_REQ, IDX_UP_RES = 2, 5
IDX_DN_REQ, IDX_DN_RES = 3, 6

# 64×64 蓝底白块 JPEG（1128 字节）——内嵌以保证脚本自包含，
# 现场/新机器无需额外素材。基恩士 iv4p 是私有格式，mock 用任意字节即可
# （上位机只做"原样复制归档"，不解析内容）。
SAMPLE_JPEG = base64.b64decode(
    "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0a"
    "HBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/2wBDAQkJCQwLDBgNDRgyIRwhMjIyMjIy"
    "MjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjL/wAARCABAAEADASIA"
    "AhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQA"
    "AAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3"
    "ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWm"
    "p6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEA"
    "AwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSEx"
    "BhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElK"
    "U1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3"
    "uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDkqKK6"
    "Xwn4T/4Sj7Z/pv2b7Ns/5Zb927d7jH3f1r6Sc4wjzS2PFjFydkc1RXpP/Cpv+o3/AOSv/wBnR/wq"
    "b/qN/wDkr/8AZ1h9cofzfgzX6tV7Hm1Fek/8Km/6jf8A5K//AGdH/Cpv+o3/AOSv/wBnR9cofzfg"
    "w+rVex5tRXS+LPCf/CL/AGP/AE37T9p3/wDLLZt27fc5+9+lc1W8JxnHmjsZSi4uzCvSfhN/zF/+"
    "2P8A7PXm1ek/Cb/mL/8AbH/2esMZ/Al8vzNcN/FR6VRRRXhHqhRRRQB5r8Wf+YR/22/9krzavSfi"
    "z/zCP+23/slebV7uD/gR+f5nlYn+Kwr0n4Tf8xf/ALY/+z15tXpPwm/5i/8A2x/9noxn8CXy/MMN"
    "/FR6VRRRXhHqhRRRQB5r8Wf+YR/22/8AZK82r0n4s/8AMI/7bf8AslebV7uD/gR+f5nlYn+Kwrpf"
    "Cfiz/hF/tn+hfaftOz/lrs27d3sc/e/SuaorecIzjyy2MoycXdHpP/C2f+oJ/wCTX/2FH/C2f+oJ"
    "/wCTX/2FebUVh9Tofy/izX6zV7npP/C2f+oJ/wCTX/2FH/C2f+oJ/wCTX/2FebUUfU6H8v4sPrNX"
    "udL4s8Wf8JR9j/0L7N9m3/8ALXfu3bfYY+7+tc1RRW8IRhHljsZSk5O7P//Z"
)

results = []


def log(msg):
    print(f"[{datetime.now():%H:%M:%S}] {msg}", flush=True)


def check(name, ok, detail=""):
    results.append((name, bool(ok), detail))
    tag = "PASS" if ok else "FAIL"
    print(f"[{tag}] {name}" + (f"  -> {detail}" if detail else ""), flush=True)


# ─────────────────────────── 配置与素材准备 ───────────────────────────
def prepare(app, template, work, sn, s7):
    """生成测试配置。模板只读，改造后写入产物目录副本。"""
    (app / "Config").mkdir(parents=True, exist_ok=True)

    cfg = json.loads(template.read_text(encoding="utf-8"))
    cams = cfg.get("cameras") or []
    if len(cams) < 2:
        raise RuntimeError(f"配置模板里相机不足 2 台（实际 {len(cams)}），无法做双相机验证")
    up, dn = cams[0], cams[1]

    for cam, port, ftp in ((up, CAM_UP_PORT, work / "ftp_up"),
                           (dn, CAM_DN_PORT, work / "ftp_down")):
        cam["ipAddress"] = "127.0.0.1"
        cam["commandPort"] = port
        cam["ftpUploadDir"] = str(ftp)
        cam["responseTimeoutMs"] = 4000
        cam["imageWaitMs"] = 4000
        # 每台相机只保留 U171-A 点位 1 → 应检点位 2 个，整件一拍即结算，
        # 避免 21 个点位串行跑几分钟（验证目标是通讯链路，不是节拍性能）。
        cam["modelStationPrograms"] = [
            {"modelName": "U171-A", "programs": [{"stationNo": 1, "programNo": 0}]}
        ]
        cam["stationPrograms"] = []
    cfg["cameras"] = [up, dn]
    cfg["productModel"] = "U171-A"

    sc = (cfg.get("scanners") or [{}])[0]
    sc["enabled"] = True
    sc["mode"] = "Tcp"          # 串口分支不走本脚本 mock
    sc["ipAddress"] = "127.0.0.1"
    sc["port"] = SCANNER_PORT
    sc["triggerCommand"] = "LON"
    cfg["scanners"] = [sc]

    cfg["image"]["saveRootDir"] = str(work / "archive")
    cfg["report"]["enabled"] = True

    # 窗口 ↔ 点位映射：窗口1=上相机点位1、窗口2=下相机点位1。
    # cameraId 必须取自模板（现场编号上=2 下=1），不能写死。
    cfg["display"]["windowPointMaps"] = [{
        "modelName": "U171-A",
        "points": [
            {"cameraId": int(up.get("cameraId") or 2), "stationNo": 1},
            {"cameraId": int(dn.get("cameraId") or 1), "stationNo": 1},
        ],
        "extraWindows": 0,
        # V3.0.0：窗口启用状态改为按型号存（display.windowPointMaps[].enabled），
        # 全局 display.windowEnabled 已删除，这里不再写它。
        "enabled": [True, True],
    }]
    cfg["display"]["windowStationMap"] = [1, 1]
    cfg["display"].pop("windowEnabled", None)
    cfg["display"]["autoFit"] = True

    # ── S7-300 中转 ──
    # 三种模式：
    #   s7 == "live"  → 指向本机 mock S7-300（真实 S7 协议），验证 DB1 写入与三拍握手
    #   s7 == "fail"  → 指向不可达 IP，验证退避重连不拖累生产（历史口径）
    #   s7 == ""      → 关闭 S7 中转（本脚本的默认，不引入无关变量）
    relay = dict(cfg.get("s7Relay") or {})
    if s7 == "live":
        relay.update({
            "enabled": True,
            "ipAddress": "127.0.0.1",
            "cpuType": "S7300",
            "rack": 0,
            "slot": 2,
            "dataBlock": 1,
            "timeoutMs": 3000,
            "writeIntervalMs": 200,
            "heartbeatIntervalMs": 1000,
            "boolByteOffset": S7_OFF_BOOL,
            "plcHeartbeatBit": S7_BIT_PLC_HB,
            "mesHeartbeatBit": S7_BIT_MES_HB,
            "readReadyBit": S7_BIT_READY,
            "readCompleteBit": S7_BIT_COMPLETE,
            "barcodeOffset": S7_OFF_BARCODE,
            "resultOffset": S7_OFF_RESULT,
            "barcodeMaxChars": S7_BARCODE_CHARS,
            "resultMode": "Aggregate",
            "clearOnNewPiece": True,
            # 详细日志打开：本测试要逐信号对账（现场排查同款开关）
            "verboseLog": True,
        })
        cfg["s7Relay"] = relay
        log("S7 中转已启用：127.0.0.1:102（mock S7-300，真实 S7 协议）")
    elif s7 == "fail":
        # 故障专项：指向本机 102（无服务 → 连接被拒 → 指数退避重连）。
        # 用 800ms 超时让退避阶梯（2/4/8s）在测试窗口内跑完。
        relay.update({"enabled": True, "ipAddress": "127.0.0.1", "timeoutMs": 800})
        cfg["s7Relay"] = relay
        log("S7 中转已启用：127.0.0.1:102（预期连接失败 + 退避重连）")
    else:
        relay["enabled"] = False
        cfg["s7Relay"] = relay

    (app / "Config" / "appconfig.json").write_text(
        json.dumps(cfg, ensure_ascii=False, indent=2), encoding="utf-8")
    log(f"测试配置已写入 {app / 'Config' / 'appconfig.json'}")
    log(f"测试 SN={sn}；相机 上:{CAM_UP_PORT} 下:{CAM_DN_PORT}；扫码枪 {SCANNER_PORT}")


# ─────────────────────────── Modbus 主站（手写 MBAP） ───────────────────────────
class ModbusMaster:
    """
    手写 Modbus TCP 主站——直接对打 NModbus 从站，验证字节级协议。

    MBAP：tid(2) + proto(2)=0 + length(2) + unit(1)；length = 1 + len(PDU)
    FC3 响应 PDU：fc(1) + byteCount(1) + data(byteCount)
      ⚠️ byteCount 是【字节数】不是寄存器个数——首版脚本在这里把 2 字节当成
      2 个寄存器，误报"扫码结果读不到"，排查了半天。别再踩。
    """

    def __init__(self, host="127.0.0.1", port=MODBUS_PORT, timeout=5.0):
        self.sock = socket.create_connection((host, port), timeout=timeout)
        self.sock.settimeout(timeout)
        self.tid = 0

    def _recv_exact(self, n):
        buf = b""
        while len(buf) < n:
            chunk = self.sock.recv(n - len(buf))
            if not chunk:
                raise ConnectionError(f"Modbus 连接被对端关闭（已收 {len(buf)}/{n} 字节）")
            buf += chunk
        return buf

    def _txn(self, pdu):
        self.tid = (self.tid + 1) & 0xFFFF
        self.sock.sendall(struct.pack(">HHHB", self.tid, 0, len(pdu) + 1, 1) + pdu)
        hdr = self._recv_exact(7)
        tid, _proto, length, _unit = struct.unpack(">HHHB", hdr)
        body = self._recv_exact(length - 1)
        if tid != self.tid:
            raise RuntimeError(f"Modbus 事务号不匹配：期望 {self.tid}，收到 {tid}")
        if body[0] & 0x80:
            raise RuntimeError(f"Modbus 异常响应：FC={body[0] & 0x7F} code={body[1]}")
        return body

    def read(self, addr, count=1):
        body = self._txn(struct.pack(">BHH", 3, addr, count))
        if body[0] != 3:
            raise RuntimeError(f"期望 FC3，收到 FC{body[0]}")
        bc = body[1]
        data = body[2:2 + bc]
        if len(data) != bc:
            raise RuntimeError(f"FC3 数据不完整：期望 {bc} 字节，实收 {len(data)}")
        return struct.unpack(">" + "H" * (bc // 2), data)

    def read1(self, addr):
        return self.read(addr, 1)[0]

    def write(self, addr, value):
        body = self._txn(struct.pack(">BHH", 6, addr, value))
        if body[0] != 6:
            raise RuntimeError(f"期望 FC6 回显，收到 FC{body[0]}")

    def close(self):
        try:
            self.sock.close()
        except Exception:
            pass


# ─────────────────────────── mock 扫码枪 TCP 服务端 ───────────────────────────
class ScannerServer(threading.Thread):
    """
    模拟基恩士 SR 系列（TCP 无协议模式）：
      - V3.0.11 起上位机连接/重连成功**不再自动发 LON**（避免重连立刻读回上一件旧码），
        触发指令只在每件受理扫码请求、等码期连接恢复补发、读码失败重试时发送
      - 真实扫码枪每次收到 LON 都重新读码并推一条码（所以每次 LON 都推码；
        旧版 mock 把首次 LON 当"服务自动发的"跳过，V3.0.11 取消自动 LON 后首次即业务触发）
    """

    def __init__(self, port, sn):
        super().__init__(daemon=True)
        self.port = port
        self.sn = sn
        self.stop_flag = False
        self.lon_count = 0
        self.sn_count = 0
        self.sn_sent = False      # 至少推过一次（兼容旧断言写法）
        self.conns = []
        self.lock = threading.Lock()

    def run(self):
        srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        srv.bind(("127.0.0.1", self.port))
        srv.listen(4)
        srv.settimeout(0.5)
        log(f"mock 扫码枪已监听 127.0.0.1:{self.port}")
        while not self.stop_flag:
            try:
                conn, addr = srv.accept()
            except socket.timeout:
                continue
            except OSError:
                break
            with self.lock:
                self.conns.append(conn)
            log(f"扫码枪：上位机已连入 {addr}")
            # ⚠️ 方法名必须是 _conn_loop，不能叫 _handle：Python 3.13 的
            # threading.Thread.__init__ 里有 self._handle = _ThreadHandle()，
            # 会把子类同名方法整个覆盖掉 → 子线程启动即 TypeError
            # "'_thread._ThreadHandle' object is not callable"（实测踩过）。
            # 3.14 已把该属性改名为 _os_thread_handle，但 3.13 仍在广泛使用。
            threading.Thread(target=self._conn_loop, args=(conn,), daemon=True).start()
        try:
            srv.close()
        except Exception:
            pass

    def _conn_loop(self, conn):
        buf = b""
        conn.settimeout(0.5)
        while not self.stop_flag:
            try:
                data = conn.recv(1024)
            except socket.timeout:
                continue
            except OSError:
                break
            if not data:
                break
            buf += data
            while True:
                # 无协议模式帧结束符可能是 \r / \n / \r\n 之一，取最近的分隔
                positions = [i for i in (buf.find(b"\r"), buf.find(b"\n")) if i >= 0]
                if not positions:
                    break
                i = min(positions)
                line = buf[:i].decode("ascii", "ignore").strip()
                buf = buf[i + 1:]
                if line:
                    self._on_line(conn, line)
        try:
            conn.close()
        except Exception:
            pass

    def _on_line(self, conn, line):
        if not line.upper().startswith("LON"):
            return
        with self.lock:
            self.lon_count += 1
            n = self.lon_count
        log(f"扫码枪收到 LON（第 {n} 次）")
        time.sleep(0.25)  # 模拟真实读码耗时（上限 4s 超时的 1/16，不影响节拍）
        try:
            conn.sendall((self.sn + "\r\n").encode("ascii"))
        except OSError:
            return
        with self.lock:
            self.sn_sent = True
            self.sn_count += 1
            c = self.sn_count
        log(f"扫码枪已推送条码 {self.sn}（第 {c} 次）")

    def stop(self):
        self.stop_flag = True
        with self.lock:
            conns = list(self.conns)
        for c in conns:
            try:
                c.close()
            except Exception:
                pass


# ─────────────────────────── mock S7-300（snap7 真实协议）+ mock MES ───────────────────────────
class S7MockServer(threading.Thread):
    """
    用 snap7 起的 **真实 S7 协议** S7-300 模拟器，外加一个站在 MES 视角的取数器。

    为什么必须有它：e2e-mock.py 原来对 S7-300 中转只测了「指向不可达 IP → 退避重连」，
    也就是**只测了故障路径**。上位机真连上 S7-300 之后，DB1 里到底写了什么，
    从来没有被端到端验证过——而这正是现场最关键的一段（MES 只读 DB1，写错一个字节
    = MES 永远收不到 / 收错）。V2.18.7~V2.18.11 连续四个版本都在修这一段，
    每一条都是现场事故，却没有一条有自动化回归。

    MES 侧行为严格按现场点表走：
      - 只在 Read_ready(D4200.2)=1 时取数（不轮询、不抢读）
      - 取走条码（String[18]）与判定（REAL）后，把 COMPLETE(D4200.3) 置 1
      - MES_heartbeat(D4200.1) 每秒翻转（上位机**只读不改**这一位）
      - `mes_stop=True` 时 MES 不再动作（测上位机的 READY 超时兜底）
    """

    def __init__(self, port, mes_stop=False):
        super().__init__(daemon=True)
        self.port = port
        self.mes_stop = mes_stop
        self.srv = None
        self.cli = None
        self.stop_flag = False
        self.records = []       # MES 每次取到的件：{sn, result, raw}
        self.hb_toggles = 0
        self.reconnects = 0     # mock MES 客户端重连次数（>0 说明 mock 侧抖过，不是产品问题）
        self._ready_seen = False
        self.error = None
        self._lock = threading.Lock()

    def run(self):
        try:
            import snap7
            self.srv = snap7.server.Server()
            self.srv.set_param("LocalPort", self.port)
            self.srv.set_param("RemotePort", self.port)
            self.srv.register_area(snap7.type.SrvArea.DB, 1, bytearray(S7_DB_SIZE))
            self.srv.start(self.port)
            log(f"mock S7-300 已启动：127.0.0.1:{self.port}，DB1 = {S7_DB_SIZE} 字节")
            # MES 视角的读/写通道（与上位机是并列的两个 S7 客户端）
            self.cli = snap7.client.Client()
            self.cli.connect("127.0.0.1", 0, 2, self.port)
            log("mock MES 已连上 S7-300")
            last_hb = 0.0
            while not self.stop_flag:
                now = time.time()
                if now - last_hb >= 1.0 and not self.mes_stop:
                    self._mes_heartbeat()
                    last_hb = now
                self._poll_ready()
                time.sleep(0.05)
        except Exception as ex:
            self.error = f"{type(ex).__name__}: {ex}"
            log(f"mock S7 异常：{self.error}")

    def _ensure_cli(self):
        """
        保证 MES 侧客户端可用。

        【为什么需要重连】snap7 的客户端连接在长时间高频读写后可能被服务端断开
        （服务端 max_clients / PDU 协商 / 内部超时），实测出现过
        `S7ConnectionError: Not connected`——**那是 mock 侧的问题，不是产品的**，
        但会让断言假失败。所以这里做"读失败即重连"，并把重连次数记下来供排查。
        """
        if self.cli is not None:
            try:
                if self.cli.get_connected():
                    return True
            except Exception:
                pass
        try:
            if self.cli is not None:
                self.cli.destroy()
        except Exception:
            pass
        try:
            import snap7
            self.cli = snap7.client.Client()
            self.cli.connect("127.0.0.1", 0, 2, self.port)
            with self._lock:
                self.reconnects += 1
            log(f"mock MES 客户端已重连（第 {self.reconnects} 次）")
            return True
        except Exception as ex:
            self.cli = None
            log(f"mock MES 客户端重连失败（忽略，等下轮再试）：{ex}")
            return False

    def _mes_heartbeat(self):
        """MES 写自己的心跳位（D4200.1）——上位机必须**只读**这一位，不得覆盖。"""
        if not self._ensure_cli():
            return
        try:
            b = self.cli.db_read(1, S7_OFF_BOOL, 1)[0]
            self.cli.db_write(1, S7_OFF_BOOL, bytes([b | (1 << S7_BIT_MES_HB)]))
            with self._lock:
                self.hb_toggles += 1
        except Exception:
            # 读失败 → 下轮重连（不把异常抛给主线程，避免整轮测试崩掉）
            pass

    def _poll_ready(self):
        """MES 只在 READY=1 时取数；取完置 COMPLETE=1（同一轮握手只取一次）。"""
        if not self._ensure_cli():
            return
        try:
            b = self.cli.db_read(1, S7_OFF_BOOL, 1)[0]
            ready = (b & (1 << S7_BIT_READY)) != 0
            if not ready:
                self._ready_seen = False
                return
            if self._ready_seen:
                return
            self._ready_seen = True
            raw = self.cli.db_read(1, S7_OFF_BARCODE, 2 + S7_BARCODE_CHARS)
            max_len, act_len = raw[0], raw[1]
            n = max(0, min(act_len, S7_BARCODE_CHARS))
            sn = raw[2:2 + n].decode("ascii", "replace")
            result = struct.unpack(">f", self.cli.db_read(1, S7_OFF_RESULT, 4))[0]
            with self._lock:
                self.records.append({"sn": sn, "result": result,
                                     "max_len": max_len, "act_len": act_len,
                                     "raw": raw.hex()})
            log(f"  MES 取到一件：SN=\"{sn}\" 判定={result}（maxLen={max_len} actLen={act_len}）")
            if self.mes_stop:
                return          # MES 停机 → 上位机 READY 超时兜底该生效
            b2 = self.cli.db_read(1, S7_OFF_BOOL, 1)[0]
            self.cli.db_write(1, S7_OFF_BOOL, bytes([b2 | (1 << S7_BIT_COMPLETE)]))
        except Exception:
            # 读失败 → 下轮重连
            pass

    def read_bool_byte(self):
        """读 DB1 的布尔字节（带一次重连重试）。"""
        for _ in range(2):
            try:
                self._ensure_cli()
                return self.cli.db_read(1, S7_OFF_BOOL, 1)[0]
            except Exception:
                time.sleep(0.3)
        raise RuntimeError("mock MES 读取 DB1 布尔字节失败（已重连重试）")

    def read_barcode(self):
        for _ in range(2):
            try:
                self._ensure_cli()
                return self.cli.db_read(1, S7_OFF_BARCODE, 2 + S7_BARCODE_CHARS)
            except Exception:
                time.sleep(0.3)
        raise RuntimeError("mock MES 读取 DB1 条码区失败（已重连重试）")

    def read_result(self):
        for _ in range(2):
            try:
                self._ensure_cli()
                return struct.unpack(">f", self.cli.db_read(1, S7_OFF_RESULT, 4))[0]
            except Exception:
                time.sleep(0.3)
        raise RuntimeError("mock MES 读取 DB1 判定区失败（已重连重试）")

    def stop(self):
        self.stop_flag = True
        try:
            if self.cli:
                self.cli.destroy()
        except Exception:
            pass
        try:
            if self.srv:
                self.srv.stop()
        except Exception:
            pass


# ─────────────────────────── mock 基恩士相机 TCP 服务端 ───────────────────────────
class CameraServer(threading.Thread):
    """
    模拟基恩士 IV4 无协议通讯（一连接一指令一应答，\r 结束）：
        PW,nnn → PW                    切程序
        T2     → RT,<计数>,OK,01,OK    触发+判定（同时把 jpeg+iv4p 落到 FTP 目录）
        OF,nn  → OF                    设置输出格式
        PR     → PR,000                读当前程序号
        T1     → T1                    仅触发
    真实相机由 FTP 推图（本脚本直接写文件 = 模拟 FTP 落地）。

    【落图时序】先写 iv4p 再写 jpeg：上位机"事件路径优先"取图时按 jpeg 事件
    找同主名 iv4p，反过来（iv4p 后到）会退化成"iv4p=null + WARN"。
    【文件序号】每次触发用递增编号 mock_0001/0002…，避免同名覆盖导致
    FileSystemWatcher 偶发丢事件。
    """

    def __init__(self, port, ftp_dir, name, verdict="OK"):
        super().__init__(daemon=True)
        self.port = port
        self.ftp_dir = Path(ftp_dir)
        self.name = name
        # 判定结果："OK" 或 "NG"——NG 用来验证 NG 判定链路（结果寄存器写 2 /
        # 整件汇总 NG 优先 / 归档落 NG 目录 / S7 Result=2.0）
        self.verdict = verdict
        self.stop_flag = False
        self.commands = []
        self.trigger_count = 0
        self.conns = []
        self.lock = threading.Lock()

    def run(self):
        srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        srv.bind(("127.0.0.1", self.port))
        srv.listen(4)
        srv.settimeout(0.5)
        log(f"mock 相机[{self.name}] 已监听 127.0.0.1:{self.port}（FTP 目录 {self.ftp_dir}）")
        while not self.stop_flag:
            try:
                conn, addr = srv.accept()
            except socket.timeout:
                continue
            except OSError:
                break
            with self.lock:
                self.conns.append(conn)
            log(f"相机[{self.name}]：上位机已连入 {addr}")
            # 同 ScannerServer：方法名不能用 _handle（Python 3.13 threading 内部占用）
            threading.Thread(target=self._conn_loop, args=(conn,), daemon=True).start()
        try:
            srv.close()
        except Exception:
            pass

    def _conn_loop(self, conn):
        buf = b""
        conn.settimeout(0.5)
        while not self.stop_flag:
            try:
                data = conn.recv(1024)
            except socket.timeout:
                continue
            except OSError:
                break
            if not data:
                break
            buf += data
            while True:
                positions = [i for i in (buf.find(b"\r"), buf.find(b"\n")) if i >= 0]
                if not positions:
                    break
                i = min(positions)
                line = buf[:i].decode("ascii", "ignore").strip()
                buf = buf[i + 1:]
                if line:
                    self._on_line(conn, line)
        try:
            conn.close()
        except Exception:
            pass

    def _on_line(self, conn, line):
        with self.lock:
            self.commands.append(line)
        up = line.upper()
        if up.startswith("PW"):
            log(f"相机[{self.name}] 收到指令 {line}")
            self._safe_send(conn, b"PW\r\n")
        elif up.startswith("T2"):
            log(f"相机[{self.name}] 收到指令 {line}")
            with self.lock:
                self.trigger_count += 1
                n = self.trigger_count
            self._drop_images(n)
            if self.verdict.upper() == "NG":
                # NG 应答：详细格式第 3 个字段为 NG（上位机"任一明文 NG 即判 NG"）
                self._safe_send(conn, b"RT,00001,NG,01,NG\r\n")
                log(f"相机[{self.name}] 已应答判定 NG（第 {n} 次触发），图已落 FTP")
            else:
                self._safe_send(conn, b"RT,00001,OK,01,OK\r\n")
                log(f"相机[{self.name}] 已应答判定 OK（第 {n} 次触发），图已落 FTP")
        elif up.startswith("OF"):
            log(f"相机[{self.name}] 收到指令 {line}")
            self._safe_send(conn, b"OF\r\n")
        elif up.startswith("PR"):
            log(f"相机[{self.name}] 收到指令 {line}")
            self._safe_send(conn, b"PR,000\r\n")
        elif up.startswith("T1"):
            log(f"相机[{self.name}] 收到指令 {line}")
            self._safe_send(conn, b"T1\r\n")
        else:
            self._safe_send(conn, b"ER\r\n")

    def _drop_images(self, n):
        """把一对图写进 FTP 目录（模拟相机推图）。iv4p 先落、jpeg 后落。"""
        base = f"mock_{n:04d}"
        try:
            (self.ftp_dir / f"{base}.iv4p").write_bytes(b"IV4P-MOCK-" + base.encode("ascii"))
            (self.ftp_dir / f"{base}.jpeg").write_bytes(SAMPLE_JPEG)
        except OSError as ex:
            log(f"相机[{self.name}] 写图失败：{ex}")

    @staticmethod
    def _safe_send(conn, payload):
        try:
            conn.sendall(payload)
        except OSError:
            pass

    def stop(self):
        self.stop_flag = True
        with self.lock:
            conns = list(self.conns)
        for c in conns:
            try:
                c.close()
            except Exception:
                pass


# ─────────────────────────── 工具 ───────────────────────────
def wait_until(fn, timeout, desc, interval=0.1):
    """轮询等待条件成立，返回耗时秒数；超时抛 TimeoutError（带最后值，便于排查）。"""
    t0 = time.time()
    last = None
    while time.time() - t0 < timeout:
        try:
            last = fn()
            if last:
                return time.time() - t0
        except Exception as ex:
            last = f"{type(ex).__name__}: {ex}"
        time.sleep(interval)
    raise TimeoutError(f"等待超时 {timeout}s：{desc}（最后值 {last!r}）")


def connect_modbus(timeout):
    """等上位机从站起来（进程启动 + 服务初始化要几秒），期间允许连接被拒。"""
    t0 = time.time()
    last = None
    while time.time() - t0 < timeout:
        try:
            return ModbusMaster()
        except OSError as ex:
            last = ex
            time.sleep(0.5)
    raise TimeoutError(f"{timeout}s 内未能连上 Modbus 从站 :{MODBUS_PORT}（最后错误：{last}）")


def find_main_windows(pid):
    """找进程的可见顶层窗口（主窗体标题是中文「光阑视界」，英文模式下是 IrisVision）。"""
    user32 = ctypes.windll.user32
    found = []

    @ctypes.WINFUNCTYPE(ctypes.c_bool, ctypes.c_void_p, ctypes.c_void_p)
    def cb(hwnd, _lparam):
        p = ctypes.c_ulong()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(p))
        if p.value == pid and user32.IsWindowVisible(hwnd):
            buf = ctypes.create_unicode_buffer(512)
            user32.GetWindowTextW(hwnd, buf, 512)
            title = buf.value
            if title and ("光阑视界" in title or "IrisVision" in title):
                found.append((hwnd, title))
        return True

    user32.EnumWindows(cb, 0)
    if not found:
        allw = []

        @ctypes.WINFUNCTYPE(ctypes.c_bool, ctypes.c_void_p, ctypes.c_void_p)
        def cb2(hwnd, _lparam):
            p = ctypes.c_ulong()
            user32.GetWindowThreadProcessId(hwnd, ctypes.byref(p))
            if p.value == pid and user32.IsWindowVisible(hwnd):
                b = ctypes.create_unicode_buffer(512)
                user32.GetWindowTextW(hwnd, b, 512)
                allw.append(b.value)
            return True

        user32.EnumWindows(cb2, 0)
        log(f"该进程可见窗口标题：{allw!r}")
    return found


def close_app(pid, timeout=30):
    """
    优雅关闭：对主窗体发 WM_CLOSE（FormClosing 里会 Dispose 各服务，
    ReportService 的 SQLite 写线程 Join 5s 落库——强杀会丢件级报表）。
    """
    WM_CLOSE = 0x0010
    wins = find_main_windows(pid)
    if not wins:
        log("未找到主窗体，尝试直接终止进程")
        return False
    for hwnd, title in wins:
        log(f"向窗体发送 WM_CLOSE：{title!r}")
        ctypes.windll.user32.PostMessageW(hwnd, WM_CLOSE, 0, 0)
    return True


def read_log_text(app):
    logs = sorted((app / "Logs").glob("*.log"), key=lambda p: p.stat().st_mtime, reverse=True)
    if not logs:
        return ""
    return logs[0].read_text(encoding="utf-8", errors="replace")


def kill_stale_processes():
    """
    单实例 Mutex（IrisVision_SingleInstance）：残留进程会让新进程秒退。
    只按映像名杀——脚本定位是"发布前验证机"，不区分 Debug/混淆路径。
    """
    try:
        subprocess.run(["taskkill", "/F", "/IM", EXE_NAME],
                       capture_output=True, timeout=10)
        time.sleep(1.0)
    except Exception:
        pass


# ─────────────────────────── 产物目录隔离（备份/恢复） ───────────────────────────
def find_issuer_key():
    """找激活码签发私钥（厂商内部文件，绝不入库、绝不进发布包）。

    优先 <仓库根>/ThirdParty/kaleidoscope/Tools/LicenseIssuer/bin/{Debug,Release} 下的
    私钥文件（**扩展名是 .dat**，DPAPI 保护格式；不同版本可能是 .key，两个都探）。
    退化到 %USERPROFILE%/.irisvision/ 下的同名文件。
    **排除含 integrity 的** —— 那是完整性签名私钥，签不出激活码，用错会直接验签失败。
    """
    repo = Path(__file__).resolve().parents[4]
    cands = []
    for cfg in ("Debug", "Release"):
        d = repo / "ThirdParty" / "kaleidoscope" / "Tools" / "LicenseIssuer" / "bin" / cfg
        if d.is_dir():
            for pat in ("*.dat", "*.key"):
                cands += [p for p in sorted(d.glob(pat))
                          if "integrity" not in p.name.lower()]
    home = Path(os.environ.get("USERPROFILE", ".")) / ".irisvision"
    if home.is_dir():
        for pat in ("*.dat", "*.key"):
            cands += [p for p in sorted(home.glob(pat))
                      if "integrity" not in p.name.lower()]
    return cands[0] if cands else None


def inject_license(app, tool):
    """【V3.0.25】用厂商签发私钥现场签一个激活码 → 写 app\\MainSetting\\LicenseState.ini。

    为什么必须有：V3.0.25 起**未激活的软件不与任何现场设备通讯**（汇川 PLC 不监听 502、
    相机不建连、S7-300 不写 DB1、扫码枪不连）→ 被测程序会拒绝一切通讯，e2e 的三通道
    握手全部失败。这里走的是**与现场完全相同的真实签名判定路径**（不是"测试后门"：
    宿主代码里没有任何测试放行开关/环境变量，那种后门在混淆后的发布版里同样存在）。

    返回 True=注入成功；False=跳过/失败（调用方要给出明确提示，避免误导性的断言失败）。
    """
    if not tool or not os.path.isfile(tool):
        log("[授权注入] 跳过：未提供授权注入工具（--license-tool）")
        return False
    key = find_issuer_key()
    if key is None:
        log("[授权注入] 跳过：找不到激活码签发私钥"
            "（ThirdParty\\kaleidoscope\\Tools\\LicenseIssuer\\bin\\*.key）")
        return False
    try:
        r = subprocess.run([str(tool), str(app), str(key)],
                           capture_output=True, text=True, timeout=120)
    except Exception as ex:
        log(f"[授权注入] 调用工具失败：{ex}")
        return False
    out = (r.stdout or "").strip()
    err = (r.stderr or "").strip()
    if r.returncode != 0:
        log(f"[授权注入] 失败：{err or out}")
        return False
    log(f"[授权注入] {out}")
    return True


def isolate_app_state(app, work, restore):
    """
    把产物目录的运行时状态（Config/Logs/MainSetting）整体移进工作目录，
    测试完移回。避免在"有现场数据"的目录里跑测试时丢掉授权状态/报表库/配置。
    返回 (moved_dirs, backup_root)。
    """
    backup = work / "app_backup"
    moved = []
    if not restore:
        (app / "Config").mkdir(parents=True, exist_ok=True)
        return moved, backup
    for name in ("Config", "Logs", "MainSetting"):
        src = app / name
        if src.exists():
            backup.mkdir(parents=True, exist_ok=True)
            shutil.move(str(src), str(backup / name))
            moved.append(name)
            log(f"已隔离产物目录运行时数据：{name} → 工作目录备份")
    (app / "Config").mkdir(parents=True, exist_ok=True)
    return moved, backup


def restore_app_state(app, moved, backup):
    for name in moved:
        src = backup / name
        dst = app / name
        if not src.exists():
            continue
        if dst.exists():
            shutil.rmtree(dst, ignore_errors=True)
        try:
            shutil.move(str(src), str(dst))
            log(f"已恢复产物目录运行时数据：{name}")
        except Exception as ex:
            log(f"恢复 {name} 失败（备份仍在 {src}）：{ex}")


# ─────────────────────────── 报表断言 ───────────────────────────
def assert_report(app, sn, s7, ng=False):
    db = app / "Config" / "report.db"
    if not check_db(db):
        return

    # 只读打开：进程还在跑，WAL 模式下只读连接能安全读到已提交数据
    conn = sqlite3.connect(f"file:{db}?mode=ro", uri=True)
    conn.row_factory = sqlite3.Row
    try:
        pieces = [dict(r) for r in conn.execute(
            "select id, sn, model, total_result, station_count, ok_count, ng_count "
            "from piece_report order by id").fetchall()]
        check("件级报表 1 条", len(pieces) == 1, f"实际 {len(pieces)}")
        if pieces:
            p = pieces[0]
            check("件级 SN 正确", p["sn"] == sn, p["sn"])
            # 总结果：NG 模式下整件应为 2（任一 NG 即 NG，NG 优先不可回退）
            check(f"件级总结果 {'NG(2)' if ng else 'OK(1)'}",
                  p["total_result"] == (2 if ng else 1), str(p["total_result"]))
            # ok_count / ng_count：OK 模式=2 个 OK；NG 模式=1 OK + 1 NG
            expect_ok = 1 if ng else 2
            expect_ngc = 1 if ng else 0
            check(f"件级 ok_count={expect_ok}", p["ok_count"] == expect_ok, str(p["ok_count"]))
            check(f"件级 ng_count={expect_ngc}",
                  p["ng_count"] == expect_ngc, str(p["ng_count"]))
            check("件级 station_count=2", p["station_count"] == 2, str(p["station_count"]))
            check("件级 model=U171-A", p["model"] == "U171-A", p["model"])

        stations = [dict(r) for r in conn.execute(
            "select sn, camera_name, station_no, program_no, result, image_path "
            "from station_report order by id").fetchall()]
        check("点位明细 2 条", len(stations) == 2, f"实际 {len(stations)}")
        # 上相机 OK(1)、下相机按模式为 NG(2)/OK(1)
        expect_down = 2 if ng else 1
        by_cam = {s["camera_name"]: s["result"] for s in stations}
        check("点位明细：上相机 OK(1)", by_cam.get("上相机") == 1, str(by_cam.get("上相机")))
        check(f"点位明细：下相机 {'NG(2)' if ng else 'OK(1)'}",
              by_cam.get("下相机") == expect_down, str(by_cam.get("下相机")))
        names = {s["camera_name"] for s in stations}
        check("点位明细含上下相机", "上相机" in names and "下相机" in names, ",".join(sorted(names)))
        missing = [s["image_path"] for s in stations
                   if not s["image_path"] or not Path(s["image_path"]).exists()]
        check("点位明细归档图片存在", not missing, ";".join(missing) if missing else
              " | ".join(s["image_path"] for s in stations))
    finally:
        conn.close()


def check_db(db):
    target = datetime.now()
    deadline = time.time() + 20
    while time.time() < deadline:
        if db.exists():
            return True
        time.sleep(0.5)
    check("report.db 已生成", False, f"20s 内未出现 {db}")
    return False


# ─────────────────────────── 主流程 ───────────────────────────
def main():
    parser = argparse.ArgumentParser(
        description="IrisVision 端到端通讯验证（mock PLC/扫码枪/相机 + 报表/归档断言）")
    parser.add_argument("--app", default=os.environ.get("E2E_APP", str(DEFAULT_APP)),
                        help="被测产物目录（默认 bin\\Obfuscated；可传 bin\\Debug）")
    parser.add_argument("--template", default=str(DEFAULT_TEMPLATE),
                        help="配置模板（默认 bin\\Debug\\Config\\appconfig.json，只读）")
    parser.add_argument("--work", default=os.environ.get(
                            "E2E_WORK", str(Path(os.environ.get("TEMP", ".")) / "irisvision-e2e")),
                        help="测试工作目录（FTP/归档/备份都放这里）")
    parser.add_argument("--s7", action="store_true",
                        default=os.environ.get("E2E_S7", "0") == "1",
                        help="S7 中转故障专项（指向不可达 IP，验证退避重连不拖累生产）")
    parser.add_argument("--s7-live", action="store_true",
                        default=os.environ.get("E2E_S7_LIVE", "0") == "1",
                        help="S7 中转真实链路专项：起 mock S7-300（真实 S7 协议）+ mock MES，"
                             "验证 DB1 写入（条码 String[18]/判定 REAL/按位心跳）与三拍握手")
    parser.add_argument("--no-second-piece", action="store_true",
                        default=os.environ.get("E2E_SECOND_PIECE", "1") != "1",
                        help="不跑第二件扫码（第二件用于触发第一件报表结算）")
    parser.add_argument("--ng", action="store_true",
                        default=os.environ.get("E2E_NG", "0") == "1",
                        help="NG 判定路径：下相机应答 NG（验证结果寄存器写 2 / 整件汇总 NG 优先 / "
                             "归档落 NG 目录 / S7 Result=2.0）")
    parser.add_argument("--no-restore", action="store_true",
                        help="不备份/恢复产物目录原有 Config/Logs/MainSetting（仅干净测试副本可用）")
    parser.add_argument("--license-tool", default="",
                        help="授权注入工具路径（E2eLicenseTool.exe）：用厂商签发私钥现场签一个"
                             "激活码写进被测目录的 LicenseState.ini。V3.0.25 起未激活的软件"
                             "不与任何现场设备通讯 → 不注入则被测程序拒绝一切通讯、e2e 必挂")
    parser.add_argument("--keep", action="store_true", help="保留工作目录（默认删除，便于事后排查）")
    args = parser.parse_args()

    app = Path(args.app).resolve()
    template = Path(args.template).resolve()
    work = Path(args.work).resolve()

    if not (app / EXE_NAME).exists():
        print(f"[FATAL] 找不到被测程序 {app / EXE_NAME}")
        print("        先构建/混淆：& \".\\IrisVision\\build-obfuscated.ps1\"")
        return 2
    if not template.exists():
        print(f"[FATAL] 找不到配置模板 {template}")
        print("        先用 Debug 版运行一次并在【设置】里保存，生成 Config\\appconfig.json")
        return 2

    sn = "SN" + datetime.now().strftime("%Y%m%d%H%M%S")
    log(f"被测程序：{app}")
    log(f"配置模板：{template}（只读）")
    log(f"工作目录：{work}")

    kill_stale_processes()
    shutil.rmtree(work, ignore_errors=True)
    for d in ("ftp_up", "ftp_down", "archive"):
        (work / d).mkdir(parents=True, exist_ok=True)

    # ⚠️ 模板必须**在隔离之前**拷出来：isolate_app_state 会把 app\Config 整体搬到备份，
    # 而模板默认路径正是 app\Config\appconfig.json（用 --app bin\Debug 做对照组时
    # 模板就在被隔离目录里 → 读不到 → FileNotFoundError，首版调试踩过）。
    template_copy = work / "appconfig_template.json"
    shutil.copyfile(template, template_copy)

    # S7 模式：live=真连 mock S7-300（验证 DB1 写入）；fail=不可达 IP（验证退避重连）
    s7_mode = "live" if args.s7_live else ("fail" if args.s7 else "")
    srvs = []
    s7_mock = None
    proc = None
    mb = None
    moved, backup = isolate_app_state(app, work, not args.no_restore)
    try:
        prepare(app, template_copy, work, sn, s7_mode)

        scanner = ScannerServer(SCANNER_PORT, sn)
        cam_up = CameraServer(CAM_UP_PORT, work / "ftp_up", "上相机")
        # 下相机按 --ng 决定判 OK 还是 NG
        cam_dn = CameraServer(CAM_DN_PORT, work / "ftp_down", "下相机",
                              verdict="NG" if args.ng else "OK")
        srvs = [scanner, cam_up, cam_dn]
        if s7_mode == "live":
            try:
                import snap7  # noqa: F401  (缺库时给出明确提示而不是跑到一半崩)
            except ImportError:
                print("[FATAL] --s7-live 需要 python-snap7（S7 协议模拟器）：pip install python-snap7")
                return 2
            s7_mock = S7MockServer(S7_PORT)
            srvs.append(s7_mock)
        for srv in srvs:
            srv.start()
        time.sleep(0.5)

        # ── V3.0.25 授权注入（必须在启动被测程序之前）──────────────────────────────
        # 未激活的软件**不与任何现场设备通讯**（V3.0.25 起）：汇川 PLC 不监听 502、
        # 相机不建连、S7-300 不写 DB1、扫码枪不连 → 被测程序会拒绝一切通讯，e2e 必挂。
        # 这里用厂商签发私钥**现场签一个激活码**写进被测目录的 LicenseState.ini，
        # 让被测程序走与现场完全相同的真实判定路径放行（不是"测试后门"）。
        # 激活记录写在被测目录的 MainSetting 里 → 测完随 MainSetting 一起被还原/删除，
        # 不污染发布目录。
        if not inject_license(app, args.license_tool):
            log("[授权注入] 未生效：被测程序会因未激活拒绝一切通讯（V3.0.25 起），e2e 必然失败")
            log("  → 授权注入是 e2e 的前置条件，请检查上面 [授权注入] 行的具体原因")
            log("     （没有 --license-tool / 找不到签发私钥 / 工具编译失败 / 激活被守卫拒绝）")
            return 3
        log(f"启动被测程序 {app.name}\\{EXE_NAME}")
        proc = subprocess.Popen([str(app / EXE_NAME)], cwd=str(app))
        try:
            mb = connect_modbus(40)
            log("已连上上位机 Modbus 从站 :502")
            # 协调器重建磨合期 = max(1200, 相机应答超时) + 1000 = 5000ms，留 2s 余量
            log("等待协调器磨合期（7s）...")
            time.sleep(7.0)

            # ── 通道① 扫码 ──
            log("── 通道① 扫码 ──")
            mb.write(IDX_SCAN_REQ, 1)
            dt = wait_until(lambda: mb.read1(IDX_SCAN_RES) == 1, 25, "扫码结果 40004=1")
            check("扫码通道：40004 写入 1", True, f"{dt:.1f}s")
            mb.write(IDX_SCAN_REQ, 0)
            # 【V3.0.9 口径】PLC 把 40001 复位成 0 之后，上位机**不得**再清 40004：现场 PLC 的动作
            # 顺序是“先复位请求、后读结果”，旧实现 100ms 内抢清 → PLC 永远读到 0（卡在扫码没拿到结果）。
            # 现在结果保留到下一件受理时才复位；这里给旧实现留 1.5s 抢清窗口，值仍为 1 才算过。
            time.sleep(1.5)
            held = mb.read1(IDX_SCAN_RES)
            check("扫码通道：复位请求后 40004 仍保留 1（V3.0.9）", held == 1,
                  f"实际 {held}（=0 说明结果又被抢清了）")
            check("扫码枪收到 LON 并推码", scanner.sn_sent, f"LON 次数={scanner.lon_count}")

            # ── 通道② 上相机 ──
            log("── 通道② 上相机 ──")
            mb.write(IDX_UP_REQ, 1)
            dt = wait_until(lambda: mb.read1(IDX_UP_RES) == 1, 35, "上相机结果 40005=1")
            check("上相机通道：40005 写入 1（OK）", True, f"{dt:.1f}s")
            mb.write(IDX_UP_REQ, 0)
            dt = wait_until(lambda: mb.read1(IDX_UP_RES) == 0, 20, "上相机结果清 0")
            check("上相机通道：40005 复位为 0", True, f"{dt:.1f}s")

            # ── 通道③ 下相机 ──
            log("── 通道③ 下相机 ──")
            # NG 模式下下相机返 NG → 结果寄存器应为 2（不是 1）
            dn_expect = 2 if args.ng else 1
            mb.write(IDX_DN_REQ, 1)
            dt = wait_until(lambda: mb.read1(IDX_DN_RES) == dn_expect, 35,
                            f"下相机结果 40006={dn_expect}")
            check(f"下相机通道：40006 写入 {dn_expect}"
                  + ("（NG）" if args.ng else "（OK）"), True, f"{dt:.1f}s")
            mb.write(IDX_DN_REQ, 0)
            dt = wait_until(lambda: mb.read1(IDX_DN_RES) == 0, 20, "下相机结果清 0")
            check("下相机通道：40006 复位为 0", True, f"{dt:.1f}s")

            check("上相机指令序列含 PW + T2",
                  any(c.upper().startswith("PW") for c in cam_up.commands)
                  and any(c.upper().startswith("T2") for c in cam_up.commands),
                  ",".join(cam_up.commands))
            check("下相机指令序列含 PW + T2",
                  any(c.upper().startswith("PW") for c in cam_dn.commands)
                  and any(c.upper().startswith("T2") for c in cam_dn.commands),
                  ",".join(cam_dn.commands))
            check("上相机触发次数=1", cam_up.trigger_count == 1, f"实际 {cam_up.trigger_count}")
            check("下相机触发次数=1", cam_dn.trigger_count == 1, f"实际 {cam_dn.trigger_count}")

            # ── 第二件扫码：触发第一件结算 ──
            # ReportService.BeginPiece 会先 FinishPieceNoLock 上一件 → 件级记录此刻落库。
            # 不跑这一步就只能等进程关闭时结算（Dispose→FinishPiece），断言时序更脆。
            if not args.no_second_piece:
                log("── 第二件扫码（触发第一件结算）──")
                # 【V3.0.16 口径】e2e 把 U171-A 缩成 2 个应检点位（上相机点位1 + 下相机点位1），
                # 第一件拍完这 2 拍就"整件检测完成"（一轮做完）→ 轮询线程下一拍把 40004 清 0。
                # 所以第二件开始前 40004 应是干净的 0（不是上一件残留 1）——这正是 V3.0.16 要防的
                # "PLC 写 40001=1 的瞬间读到上一件残留 1 → 误判扫码完成 → 扫码/下相机点位触发时序错位漏触发"。
                dt = wait_until(lambda: mb.read1(IDX_SCAN_RES) == 0, 5, "第一件整件检测完成后 40004 清 0")
                check("第一件整件检测完成后 40004 已清零 0（V3.0.16）", True, f"{dt:.1f}s")
                prev = mb.read1(IDX_SCAN_RES)
                check("第二件开始前 40004 为干净 0", prev == 0, f"实际 {prev}")
                # ⚠️ 受理判据仍用"扫码枪被重新触发推码"作信号（最稳），且请求保持到读到结果
                # （真实 PLC 的行为），通道释放后协调器自然会受理这条仍为 1 的请求。
                sn_before = scanner.sn_count
                mb.write(IDX_SCAN_REQ, 1)
                dt = wait_until(lambda: scanner.sn_count > sn_before, 25, "第二件扫码枪重新推码")
                check("第二件已受理（扫码枪重新推码）", True, f"{dt:.1f}s")
                wait_until(lambda: mb.read1(IDX_SCAN_RES) == 1, 25, "第二件扫码结果=1")
                mb.write(IDX_SCAN_REQ, 0)
                time.sleep(1.0)
                held2 = mb.read1(IDX_SCAN_RES)
                check("第二件复位请求后 40004 仍保留 1（V3.0.9 释放不清；第二件未拍点位不到整件完成）",
                      held2 == 1, f"实际 {held2}")
                log("第二件扫码完成（第一件应已在此时结算落库）")

            log("等待 4s 让报表落库 / 归档完成...")
            time.sleep(4.0)

            # ── 报表断言 ──
            assert_report(app, sn, args.s7, ng=args.ng)

            # ── 归档断言 ──
            jpgs = list((work / "archive").rglob("*.jpeg"))
            iv4ps = list((work / "archive").rglob("*.iv4p"))
            check("归档 jpeg 2 个", len(jpgs) == 2, f"实际 {len(jpgs)}")
            check("归档 iv4p 2 个", len(iv4ps) == 2, f"实际 {len(iv4ps)}")
            check("归档路径含 SN", len(jpgs) == 2 and all(sn in str(p) for p in jpgs),
                  " | ".join(str(p) for p in jpgs))
            # OK/NG 分目录（存图 SubDirs 含 OK/NG 层）：
            # OK 模式 = 2 张都落 OK 目录；NG 模式 = 上相机落 OK、下相机落 NG
            ok_imgs = [p for p in jpgs if "/OK/" in p.as_posix()]
            ng_imgs = [p for p in jpgs if "/NG/" in p.as_posix()]
            if args.ng:
                check("归档按 OK/NG 分目录（上相机落 OK 目录）",
                      len(ok_imgs) == 1, f"OK 目录图数={len(ok_imgs)}")
                check("归档按 OK/NG 分目录（NG 点位落 NG 目录）",
                      len(ng_imgs) == 1, f"NG 目录图数={len(ng_imgs)}")
            else:
                check("归档按 OK/NG 分目录（两拍都落 OK 目录）",
                      len(ok_imgs) == 2 and len(ng_imgs) == 0,
                      f"OK={len(ok_imgs)} NG={len(ng_imgs)}")
            left_up = [p for p in (work / "ftp_up").iterdir() if p.suffix.lower() in (".jpeg", ".iv4p")]
            left_dn = [p for p in (work / "ftp_down").iterdir() if p.suffix.lower() in (".jpeg", ".iv4p")]
            check("FTP 上相机源已删", not left_up, ",".join(p.name for p in left_up))
            check("FTP 下相机源已删", not left_dn, ",".join(p.name for p in left_dn))

            # ── S7-300 / MES 真实链路断言（仅 --s7-live）──
            # 背景：e2e 原来对 S7 中转只测了"连不上"的故障路径。真连上 S7-300 之后
            # DB1 里写了什么，从未被验证过——而 MES 只读 DB1，写错一个字节 = 现场收不到。
            if s7_mode == "live":
                log("── S7-300 / MES 链路断言 ──")
                # ① 上位机连上了 mock S7-300
                try:
                    wait_until(lambda: s7_mock.cli is not None, 30, "mock S7 就绪")
                    check("S7-300 建连成功（HSL 客户端 ↔ mock S7-300）", True)
                except Exception as ex:
                    check("S7-300 建连成功（HSL 客户端 ↔ mock S7-300）", False, str(ex))

                # ② PLC_heartbeat(D4200.0) 在 10s 内翻转（上位机自己在写）
                try:
                    hb0 = s7_mock.read_bool_byte() & (1 << S7_BIT_PLC_HB)
                    dt = wait_until(
                        lambda: (s7_mock.read_bool_byte() & (1 << S7_BIT_PLC_HB)) != hb0,
                        12, "PLC_heartbeat 翻转")
                    check("S7：PLC_heartbeat(D4200.0) 按期翻转", True, f"{dt:.1f}s")
                except Exception as ex:
                    check("S7：PLC_heartbeat(D4200.0) 按期翻转", False, str(ex))

                # ③ MES 取到了件：条码 + 判定
                # MES 只在 READY=1 时取数，取到即证明"上位机写对了数据并正确置了 READY"。
                try:
                    wait_until(lambda: len(s7_mock.records) >= 1, 30, "MES 取到第一件")
                    rec = s7_mock.records[0]
                    check("S7：MES 取到一件（Read_ready 握手触发取数）", True,
                          f"SN={rec['sn']} 判定={rec['result']}")
                    # ④ 条码格式 = S7 String[18]：[0]=maxLen=18 / [1]=actLen / [2..]=ASCII
                    check("S7：条码区格式为 String[18]（maxLen=18）",
                          rec["max_len"] == S7_BARCODE_CHARS,
                          f"maxLen={rec['max_len']}（期望 {S7_BARCODE_CHARS}）")
                    check("S7：条码 actLen 与实际字符数一致",
                          rec["act_len"] == len(rec["sn"]),
                          f"actLen={rec['act_len']} SN 长度={len(rec['sn'])}")
                    check("S7：MES 读到的 SN 与扫码枪一致",
                          rec["sn"] == sn, f"MES={rec['sn']!r} 期望={sn!r}")
                    # ⑤ 判定 = REAL 大端（OK=1.0 / NG=2.0）；小端写反会让 MES 读成 0/大数
                    expect_result = 2.0 if args.ng else 1.0
                    check(f"S7：判定区为大端 REAL（{'NG=2.0' if args.ng else 'OK=1.0'}）",
                          abs(rec["result"] - expect_result) < 0.0001,
                          f"Result={rec['result']}（小端写反会得到 0 或超大数）")
                    # ⑥ 三拍握手：MES 置 COMPLETE 后，上位机应把 READY 清 0
                    try:
                        wait_until(
                            lambda: (s7_mock.read_bool_byte() & (1 << S7_BIT_READY)) == 0,
                            15, "Read_ready 被清 0")
                        check("S7：三拍握手完成（MES 置 COMPLETE → 上位机清 Read_ready）", True)
                    except Exception as ex:
                        check("S7：三拍握手完成（MES 置 COMPLETE → 上位机清 Read_ready）",
                              False, str(ex))
                    # ⑦ 位隔离：MES 的心跳位不能被上位机抹掉
                    # （V2.18.7 现场事故：整字节覆盖会把 MES 写的位一起清 0）
                    lost = 0
                    t_end = time.time() + 3.0
                    while time.time() < t_end:
                        if not (s7_mock.read_bool_byte() & (1 << S7_BIT_MES_HB)):
                            lost += 1
                        time.sleep(0.05)
                    check("S7：MES_heartbeat(D4200.1) 未被上位机抹掉（按位写）",
                          lost == 0, f"被清次数={lost}")
                except Exception as ex:
                    check("S7：MES 取件链路", False, f"{type(ex).__name__}: {ex}")

                # ⑧ 新件清零（V2.18.11）：第二件开始后，DB1 上应是"本件 SN + Result=0.0"，
                #    而不是上一件的结论——MES 若不按 READY 取数也不会看到旧结论。
                try:
                    time.sleep(2.0)
                    sn_now = s7_mock.read_barcode()
                    res_now = s7_mock.read_result()
                    sn_now_txt = sn_now[2:2 + min(sn_now[1], S7_BARCODE_CHARS)].decode("ascii", "replace")
                    check("S7：新件清零生效（DB1 上是本件 SN 而非上一件结论）",
                          sn_now_txt == sn and res_now == 0.0,
                          f"DB1 SN={sn_now_txt!r} Result={res_now}（期望本件 SN + 0.0）")
                except Exception as ex:
                    check("S7：新件清零生效（DB1 上是本件 SN 而非上一件结论）", False, str(ex))

            # ── S7 故障专项（仅 --s7）──
            if args.s7:
                check("S7 故障下进程仍存活", proc.poll() is None, f"ExitCode={proc.poll()}")

            # ── 日志断言 ──
            text = read_log_text(app)
            check("日志非空", len(text) > 1000, f"{len(text)} 字符")
            for kw in ("PLC 从站监听已启动", "上电初始化", sn, "T2", "归档", "扫码结果保留"):
                check(f"日志含关键字「{kw}」", kw in text)
            if args.s7:
                check("日志：S7 中转已启动", "S7-300 中转已启动" in text)
                fails = text.count("S7-300 连接失败")
                check("日志：S7 连接失败并重连（≥1 次）", fails >= 1, f"失败日志 {fails} 次")
            if not args.no_second_piece:
                # V3.0.16 精确锚点：第一件 2/2 点位完成 → 整件检测完成 → 轮询线程把 40004 清 0
                # （审计原因带"整件检测完成清零"），第二件受理时已无需走"上一件曾写 1"兜底分支。
                check("日志：整件检测完成 → 扫码结果 40004 已清零 0（V3.0.16）",
                      "整件检测完成 → 扫码结果 40004 已清零 0" in text)
                check("日志：40004 清 0 审计原因=整件检测完成清零",
                      "（原因=整件检测完成清零（一轮做完清 0，清掉上一轮残留 1））" in text)
                check("日志：第二件受理时上一件已清零（不再走“上一件曾写 1”兜底分支）",
                      "先把上一件扫码结果复位 0（上一件曾写 1）" not in text)
            if s7_mode == "live":
                # S7-300 中转的日志锚点（V2.18.7~V2.18.11 现场事故的口径）
                check("日志：S7-300 已连接", "S7-300 已连接" in text)
                check("日志：已写 DB1 并置 Read_ready", "并置 Read_ready" in text)
                check("日志：Barcord 写入明细（S7 String 格式）", "Barcord 写入 DB" in text)
                check("日志：Result 写入明细（REAL 大端）", "Result 写入 DB" in text)
                check("日志：DB1 无越界告警", "越界" not in text)
            if args.s7:
                check("日志：S7 中转已启动", "S7-300 中转已启动" in text)
                fails = text.count("S7-300 连接失败")
                check("日志：S7 连接失败并重连（≥1 次）", fails >= 1, f"失败日志 {fails} 次")
            bad = [w for w in ("未处理的异常", "Unhandled exception", "系统崩溃", "应用程序发生异常")
                   if w in text]
            check("日志无未处理异常", not bad, ",".join(bad))

        except Exception as ex:
            check("端到端流程无异常抛出", False, f"{type(ex).__name__}: {ex}")
            traceback.print_exc()
            text = read_log_text(app)
            if text:
                print("--- 日志尾部 40 行 ---")
                print("\n".join(text.splitlines()[-40:]))
        finally:
            if mb:
                mb.close()
            if proc is not None:
                log("关闭被测程序（WM_CLOSE 优雅关闭）")
                if not close_app(proc.pid):
                    proc.terminate()
                try:
                    proc.wait(timeout=30)
                    check("进程优雅退出", True, f"ExitCode={proc.returncode}")
                except subprocess.TimeoutExpired:
                    check("进程优雅退出", False, "30s 未退出，强制结束")
                    proc.kill()
                    proc.wait(timeout=10)
            for srv in srvs:
                srv.stop()
            time.sleep(0.5)

            # --keep：清理前把被测程序的运行日志/报表拷出到工作目录（否则 Logs 会随下面的清理被删掉，
            # 事后只剩"失败项"没有日志依据）
            if args.keep:
                for name in ("Logs", "Config"):
                    src = app / name
                    dst = work / ("app_" + name.lower())
                    if src.exists():
                        try:
                            if dst.exists():
                                shutil.rmtree(dst, ignore_errors=True)
                            shutil.copytree(src, dst)
                        except Exception as ex:
                            log(f"复制 {name} 失败（忽略）：{ex}")

            # 清理：默认删除本次测试生成的数据（report.db/日志/授权状态），恢复被隔离的原数据
            for name in ("Config", "Logs", "MainSetting"):
                p = app / name
                if p.exists():
                    shutil.rmtree(p, ignore_errors=True)
            restore_app_state(app, moved, backup)

            if args.keep:
                log(f"工作目录已保留：{work}")
            else:
                shutil.rmtree(work, ignore_errors=True)
    except Exception as ex:
        # 外层兜底：隔离之后、进入内层 try 之前的任何异常（如配置模板缺失），
        # 必须把产物目录的运行时数据原样恢复，绝不能把现场配置/报表留在备份里。
        check("准备阶段无异常", False, f"{type(ex).__name__}: {ex}")
        traceback.print_exc()
        for name in ("Config", "Logs", "MainSetting"):
            p = app / name
            if p.exists():
                shutil.rmtree(p, ignore_errors=True)
        restore_app_state(app, moved, backup)
        for srv in srvs:
            try:
                srv.stop()
            except Exception:
                pass
        if not args.keep:
            shutil.rmtree(work, ignore_errors=True)

    passed = sum(1 for _, ok, _ in results if ok)
    total = len(results)
    print("\n" + "=" * 70)
    print(f"结果：{passed}/{total} 通过")
    if passed != total:
        print("失败项：")
        for name, ok, detail in results:
            if not ok:
                print(f"  - {name}  {detail}")
    print("=" * 70)
    return 0 if passed == total else 1


if __name__ == "__main__":
    sys.exit(main())
