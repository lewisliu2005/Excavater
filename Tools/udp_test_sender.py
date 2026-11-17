"""模擬 ESP32 搖桿，對 Unity 的 UdpController 送 UDP 資料（不需要硬體）。

資料格式（同 ExcavatorController.cs）：L,R,小臂,迴旋,大臂,挖斗
  L / R ：0~4095，1800~2100 不動，超過 2100 前進、低於 1800 後退
  其餘   ：1000~2000 不動，>2000 往一個方向、<1000 往另一個方向

用法（先在 Unity 按 Play）：
  python Tools/udp_test_sender.py            # 自動跑一輪示範動作
  python Tools/udp_test_sender.py --manual   # 自己輸入 6 個數值
  python Tools/udp_test_sender.py --ip 192.168.1.50   # 送到另一台裝置（手機 / VR 頭盔）

注意：UdpController 會忽略「來自本機區網 IP」的封包，所以同一台電腦測試時
請用預設的 127.0.0.1，不要用廣播或本機區網 IP。
"""
import argparse
import socket
import time

NEUTRAL = [1950, 1950, 1500, 1500, 1500, 1500]

# (說明, 數值, 秒數)
DEMO = [
    ("不動（中立）", NEUTRAL, 1.0),
    ("履帶前進", [3500, 3500, 1500, 1500, 1500, 1500], 2.0),
    ("履帶後退", [600, 600, 1500, 1500, 1500, 1500], 2.0),
    ("原地轉向", [3500, 600, 1500, 1500, 1500, 1500], 2.0),
    ("迴旋 +", [1950, 1950, 1500, 2800, 1500, 1500], 2.0),
    ("迴旋 -", [1950, 1950, 1500, 200, 1500, 1500], 2.0),
    ("大臂 +", [1950, 1950, 1500, 1500, 2800, 1500], 1.5),
    ("大臂 -", [1950, 1950, 1500, 1500, 200, 1500], 1.5),
    ("小臂 +", [1950, 1950, 2800, 1500, 1500, 1500], 1.5),
    ("小臂 -", [1950, 1950, 200, 1500, 1500, 1500], 1.5),
    ("挖斗 +", [1950, 1950, 1500, 1500, 1500, 2800], 1.5),
    ("挖斗 -", [1950, 1950, 1500, 1500, 1500, 200], 1.5),
    ("回到中立", NEUTRAL, 1.0),
]


def send_for(sock, addr, values, seconds, rate):
    msg = ",".join(str(int(v)) for v in values).encode("utf-8")
    end = time.time() + seconds
    count = 0
    while time.time() < end:
        sock.sendto(msg, addr)
        count += 1
        time.sleep(1.0 / rate)
    return count


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ip", default="127.0.0.1")
    ap.add_argument("--port", type=int, default=1234)
    ap.add_argument("--rate", type=float, default=30, help="每秒送幾筆（UdpController 超過 1 秒沒收到就算斷線）")
    ap.add_argument("--manual", action="store_true")
    args = ap.parse_args()

    addr = (args.ip, args.port)
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    print(f"送往 {addr[0]}:{addr[1]}，每秒 {args.rate:g} 筆")

    if args.manual:
        print("輸入 6 個逗號分隔數值後按 Enter（例如 3500,3500,1500,1500,1500,1500），空白 Enter 結束")
        while True:
            line = input("> ").strip()
            if not line:
                break
            vals = [p.strip() for p in line.split(",")]
            if len(vals) != 6:
                print("需要 6 個數值")
                continue
            send_for(sock, addr, vals, 2.0, args.rate)
            send_for(sock, addr, NEUTRAL, 0.2, args.rate)
        return

    for label, values, secs in DEMO:
        print(f"{label:<10} {','.join(map(str, values))}")
        send_for(sock, addr, values, secs, args.rate)
    print("示範結束")


if __name__ == "__main__":
    main()
