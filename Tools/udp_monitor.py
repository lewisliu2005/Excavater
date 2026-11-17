"""直接監聽 ESP32 送出的 UDP 資料，確認「硬體到底送了什麼」。

用法（先關掉 Unity 的 Play，否則 1234 port 被 Unity 佔用）：
  python Tools/udp_monitor.py
  python Tools/udp_monitor.py --port 1234

每 0.2 秒更新一次，顯示來源 IP、原始字串、欄位數，以及 L / R 換算結果
（換算規則同 ExcavatorController：1800~2100 不動，超過 2100 前進、低於 1800 後退）。踩踏板時看 L / R 有沒有跟著變。
Ctrl+C 結束。
"""
import argparse
import socket
import time

LABELS = ["L", "R", "小臂", "迴旋", "大臂", "挖斗"]


def track_axis(v, fwd_start=2100.0, back_start=1800.0, fwd_full=4095.0, back_full=0.0, min_frac=0.3):
    if v > fwd_start:
        t = min(1.0, (v - fwd_start) / max(1.0, fwd_full - fwd_start))
        return min_frac + (1.0 - min_frac) * t
    if v < back_start:
        t = min(1.0, (back_start - v) / max(1.0, back_start - back_full))
        return -(min_frac + (1.0 - min_frac) * t)
    return 0.0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=1234)
    args = ap.parse_args()

    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    try:
        s.bind(("0.0.0.0", args.port))
    except OSError as e:
        print(f"無法監聽 port {args.port}：{e}\n→ Unity 是否還在 Play？請先停止再執行。")
        return
    s.settimeout(0.2)
    print(f"監聽 UDP {args.port} 中…（Ctrl+C 結束）")

    last, src, count, lmin, lmax, rmin, rmax = None, None, 0, None, None, None, None
    t0 = time.time()
    last_print = 0.0
    try:
        while True:
            try:
                data, (ip, _) = s.recvfrom(2048)
                last, src = data, ip
                count += 1
            except socket.timeout:
                pass
            now = time.time()
            if now - last_print < 0.2:
                continue
            last_print = now
            if last is None:
                print(f"\r還沒收到任何封包（{now - t0:0.0f} 秒）", end="", flush=True)
                continue
            text = last.decode("utf-8", errors="replace")
            parts = [p.strip() for p in text.split(",")]
            vals = []
            for p in parts[:6]:
                try:
                    vals.append(float(p))
                except ValueError:
                    vals.append(None)
            line = f"{src}  {count}筆  欄位={len(parts)}  raw={text!r}"
            if len(vals) >= 2 and vals[0] is not None and vals[1] is not None:
                lmin = vals[0] if lmin is None else min(lmin, vals[0])
                lmax = vals[0] if lmax is None else max(lmax, vals[0])
                rmin = vals[1] if rmin is None else min(rmin, vals[1])
                rmax = vals[1] if rmax is None else max(rmax, vals[1])
                line += (f"\n    L={vals[0]:.0f}→{track_axis(vals[0]):+.2f} (範圍 {lmin:.0f}~{lmax:.0f})"
                         f"   R={vals[1]:.0f}→{track_axis(vals[1]):+.2f} (範圍 {rmin:.0f}~{rmax:.0f})")
            else:
                line += "\n    L / R 欄位無法解析成數字"
            print("\033[2J\033[H" + line, flush=True)
    except KeyboardInterrupt:
        print("\n結束")


if __name__ == "__main__":
    main()
